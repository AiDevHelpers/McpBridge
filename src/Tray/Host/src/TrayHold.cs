using AiDevHelpers.Helpers.WindowsSession;
using AiDevHelpers.Updates;

namespace AiDevHelpers.Host;

/// <summary>
/// Holds the tray down while an update applies: the watchdog does not relaunch it. Separate from <see cref="McpHold"/>, which
/// stops MCP.Http, so a tray hold never stops MCP.Http and an MCP hold never stops the tray.
/// </summary>
public sealed class TrayHold
{
    private readonly object _lock = new();
    private bool _held;

    public bool IsHeld
    {
        get
        {
            lock (_lock)
            {
                return _held;
            }
        }
    }

    public void Hold()
    {
        lock (_lock)
        {
            _held = true;
        }
    }

    public void Release()
    {
        lock (_lock)
        {
            _held = false;
        }
    }
}

/// <summary>
/// The tray's side of an update: holds the watchdog off, stops the tray in every logged-on session, and waits for those trays to exit.
/// A kill, like MCP.Http's: a tool approval pending in the tray is lost. No quit is recorded, so the watchdog relaunches the tray on release.
/// </summary>
public sealed class TrayUpdateControl(Func<IReadOnlyList<SessionEntry>> sessions, ITrayProbe probe, ITrayKiller killer, TrayHold hold)
{
    public bool IsHeld => hold.IsHeld;

    public void Hold()
    {
        hold.Hold();
        foreach (var session in LoggedOn())
        {
            killer.Kill(session);
        }
    }

    public void Release() => hold.Release();

    /// <summary>Completes true when no tray runs in a logged-on session, or false when <paramref name="timeout"/> passes first.</summary>
    public async Task<bool> WaitUntilStoppedAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var timer = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timer.Token);
        while (true)
        {
            if (!LoggedOn().Any(probe.IsRunning))
            {
                return true;
            }

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), linked.Token);
            }
            catch (OperationCanceledException) when (timer.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                return false;
            }
        }
    }

    private IEnumerable<uint> LoggedOn() => SessionFilter.LoggedOn(sessions()).Select(e => e.SessionId);
}

/// <summary>The update's process control: MCP.Http and the tray are both stopped and held, and both must stop before the apply.</summary>
public sealed class UpdateHold(IMcpProcessControl mcp, TrayUpdateControl tray) : IMcpProcessControl
{
    public void Hold()
    {
        mcp.Hold();
        tray.Hold();
    }

    public void Release()
    {
        tray.Release();
        mcp.Release();
    }

    public async Task<bool> WaitUntilStoppedAsync(TimeSpan timeout, CancellationToken ct)
    {
        var results = await Task.WhenAll(mcp.WaitUntilStoppedAsync(timeout, ct), tray.WaitUntilStoppedAsync(timeout, ct));
        return results[0] && results[1];
    }
}
