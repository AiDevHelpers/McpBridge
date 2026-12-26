using System.Diagnostics;
using AiDevHelpers.Common.Logon;
using AiDevHelpers.Helpers.WindowsSession;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiDevHelpers.Host;

/// <summary>One tray process the watchdog started. HasExited turns true when it goes away.</summary>
public interface ITrayHandle
{
    bool HasExited { get; }
}

/// <summary>Starts the tray in one session. Null when the start failed.</summary>
public interface ITrayLauncher
{
    ITrayHandle? Start(uint session);
}

/// <summary>True when a tray from this install runs in the session.</summary>
public interface ITrayProbe
{
    bool IsRunning(uint session);
}

/// <summary>
/// The watchdog's decisions, with the clock, the session list, the process probe and the launcher passed in. For each
/// logged-on session it relaunches the tray after the backoff in <see cref="TrayBackoff"/>, unless a tray runs there
/// (started by anyone), the tray is held, or the watchdog has given up for that session until its next logon.
/// </summary>
public sealed class TrayWatchdogCore
{
    private readonly Func<IReadOnlyList<SessionEntry>> _sessions;
    private readonly ITrayProbe _probe;
    private readonly ITrayLauncher _launcher;
    private readonly Func<bool> _isHeld;
    private readonly Dictionary<uint, Slot> _slots = [];

    private readonly ITrayQuitGate _quits;
    private readonly ITrayHeartbeat _heartbeat;
    private readonly ITrayKiller _killer;
    private readonly Func<uint, LogonFlag> _trayAtLogon;
    private readonly Action<string>? _log;

    // Sessions where a tray has been seen running since logon. A crashed tray is relaunched there whatever TrayAtLogon says,
    // until the session logs off. A service restart clears this (in memory).
    private readonly HashSet<uint> _seenRunning = [];

    // The last reason a logon launch was skipped, per session, so a skip is logged once rather than every tick.
    private readonly Dictionary<uint, string> _lastSkip = [];

    /// <summary>A tray that has not reported within this long is hung and is killed.</summary>
    public static readonly TimeSpan HungAfter = TimeSpan.FromSeconds(60);

    public TrayWatchdogCore(
        Func<IReadOnlyList<SessionEntry>> sessions,
        ITrayProbe probe,
        ITrayLauncher launcher,
        Func<bool> isHeld,
        ITrayQuitGate? quits = null,
        ITrayHeartbeat? heartbeat = null,
        ITrayKiller? killer = null,
        Func<uint, LogonFlag>? trayAtLogon = null,
        Action<string>? log = null)
    {
        _sessions = sessions;
        _probe = probe;
        _launcher = launcher;
        _isHeld = isHeld;
        _quits = quits ?? NoQuits.Instance;
        _heartbeat = heartbeat ?? NoHeartbeat.Instance;
        _killer = killer ?? NoKiller.Instance;
        _trayAtLogon = trayAtLogon ?? (_ => LogonFlag.On);
        _log = log;
    }

    /// <summary>One pass over the logged-on sessions at <paramref name="now"/>.</summary>
    public void Tick(DateTime now)
    {
        var logged = SessionFilter.LoggedOn(_sessions()).Select(e => e.SessionId).ToHashSet();
        foreach (var gone in _slots.Keys.Where(s => !logged.Contains(s)).ToList())
        {
            _slots.Remove(gone);
        }

        _quits.ForgetSessionsNotIn(logged);
        _seenRunning.RemoveWhere(s => !logged.Contains(s));
        foreach (var gone in _lastSkip.Keys.Where(s => !logged.Contains(s)).ToList())
        {
            _lastSkip.Remove(gone);
        }

        foreach (var session in logged)
        {
            // One session's failure is logged and the others still run.
            try
            {
                TickSession(session, now);
            }
            catch (Exception ex)
            {
                _log?.Invoke($"session {session}: watchdog pass failed: {ex.Message}");
            }
        }
    }

    private void TickSession(uint session, DateTime now)
    {
        var slot = SlotFor(session);
        var running = _probe.IsRunning(session);
        if (running)
        {
            _seenRunning.Add(session);
        }

        if (slot.Handle is { } handle && handle.HasExited)
        {
            slot.Handle = null;
            slot.Failures = TrayBackoff.FailuresAfterRun(slot.Failures, now - slot.StartedAt);
            Schedule(slot, now);
        }

        if (running && _heartbeat.IsStale(session, now, HungAfter))
        {
            // A tray that stopped reporting is hung: stop it, and count the run as a failure unless it was healthy. This does not depend on
            // TrayAtLogon. Its handle is dropped so the exit is not counted twice; a repeat kill on a dying process is harmless.
            _killer.Kill(session);
            slot.Handle = null;
            slot.Failures = TrayBackoff.FailuresAfterRun(slot.Failures, now - slot.StartedAt);
            Schedule(slot, now);
            return;
        }

        if (slot.GaveUp || slot.Handle is not null || running || _isHeld() || _quits.IsQuit(session) || now < slot.NextAt)
        {
            return;
        }

        // The first start of a session follows TrayAtLogon (absent = on; unreadable starts nothing). A tray seen running there is relaunched
        // after a crash whatever the setting says, so turning the setting off does not stop the relaunch.
        if (!_seenRunning.Contains(session))
        {
            var setting = _trayAtLogon(session);
            if (setting != LogonFlag.On)
            {
                LogOnce(session, $"not started at logon: TrayAtLogon is {setting}");
                return;
            }
        }

        var started = _launcher.Start(session);
        if (started is null)
        {
            slot.Failures++;
            Schedule(slot, now);
        }
        else
        {
            slot.Handle = started;
            slot.StartedAt = now;
            _lastSkip.Remove(session);
        }
    }

    private void LogOnce(uint session, string reason)
    {
        if (_lastSkip.TryGetValue(session, out var last) && last == reason)
        {
            return;
        }

        _lastSkip[session] = reason;
        _log?.Invoke($"session {session}: {reason}");
    }

    private Slot SlotFor(uint session)
    {
        if (!_slots.TryGetValue(session, out var slot))
        {
            slot = new Slot();
            _slots[session] = slot;
        }

        return slot;
    }

    private static void Schedule(Slot slot, DateTime now)
    {
        var wait = TrayBackoff.Next(slot.Failures);
        if (wait is null)
        {
            slot.GaveUp = true;
            return;
        }

        slot.NextAt = now + wait.Value;
    }

    private sealed class Slot
    {
        public ITrayHandle? Handle { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime NextAt { get; set; } = DateTime.MinValue;
        public int Failures { get; set; }
        public bool GaveUp { get; set; }
    }
}

/// <summary>Whether a user quit the tray in a session. The watchdog does not relaunch it there.</summary>
public interface ITrayQuitGate
{
    bool IsQuit(uint session);

    void ForgetSessionsNotIn(IEnumerable<uint> loggedOn);
}

/// <summary>No heartbeat reader wired: nothing is ever stale.</summary>
internal sealed class NoHeartbeat : ITrayHeartbeat
{
    public static readonly NoHeartbeat Instance = new();

    public bool IsStale(uint session, DateTime now, TimeSpan limit) => false;
}

/// <summary>No killer wired: nothing is stopped.</summary>
internal sealed class NoKiller : ITrayKiller
{
    public static readonly NoKiller Instance = new();

    public void Kill(uint session)
    {
    }
}

/// <summary>No quits recorded; the default when the quit store is not wired.</summary>
internal sealed class NoQuits : ITrayQuitGate
{
    public static readonly NoQuits Instance = new();

    public bool IsQuit(uint session) => false;

    public void ForgetSessionsNotIn(IEnumerable<uint> loggedOn)
    {
    }
}

/// <summary>Reads quits from the store, resolving the session's user SID.</summary>
public sealed class StoreQuitGate(TrayQuitStore store) : ITrayQuitGate
{
    public bool IsQuit(uint session) => UserSession.GetUserSid(session) is { } sid && store.IsQuit(sid.Value, session);

    public void ForgetSessionsNotIn(IEnumerable<uint> loggedOn) => store.ForgetSessionsNotIn(loggedOn);
}

/// <summary>Runs <see cref="TrayWatchdogCore"/> every 10 seconds for the life of the service.</summary>
public sealed class TrayWatchdog(TrayWatchdogCore core, ILogger<TrayWatchdog> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                core.Tick(DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "The tray watchdog pass failed; it will try again in 10 seconds.");
            }
        }
    }
}

/// <summary>Adapts <see cref="ISessionLauncher"/> to the tray: starts the tray exe in a session as that user.</summary>
public sealed class TrayLauncher(ISessionLauncher inner, string trayExe) : ITrayLauncher
{
    public ITrayHandle? Start(uint session)
    {
        var process = inner.Start(session, trayExe, string.Empty, Path.GetDirectoryName(trayExe)!);
        return process is null ? null : new ProcessHandle(process);
    }

    private sealed class ProcessHandle(Process process) : ITrayHandle
    {
        public bool HasExited => process.HasExited;
    }
}
