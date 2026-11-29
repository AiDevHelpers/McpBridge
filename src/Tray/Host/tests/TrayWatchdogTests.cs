using AiDevHelpers.Helpers.WindowsSession;
using AiDevHelpers.Host;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class TrayWatchdogTests
{
    private static readonly DateTime T0 = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Handle : ITrayHandle
    {
        public bool HasExited { get; set; }
    }

    private sealed class Launcher : ITrayLauncher
    {
        public List<uint> Starts { get; } = [];
        public bool Fail { get; set; }
        public Handle? Last { get; private set; }

        public ITrayHandle? Start(uint session)
        {
            Starts.Add(session);
            if (Fail)
            {
                return null;
            }

            Last = new Handle();
            return Last;
        }
    }

    private sealed class Probe(params uint[] running) : ITrayProbe
    {
        public HashSet<uint> Running { get; } = [.. running];

        public bool IsRunning(uint session) => Running.Contains(session);
    }

    private static TrayWatchdogCore Core(Launcher launcher, Probe probe, IEnumerable<SessionEntry> sessions, bool held = false) =>
        new(() => sessions.ToList(), probe, launcher, () => held);

    private static readonly SessionEntry User1 = new(1, 0, HasUser: true);

    [Fact]
    public void LaunchesWhenNoTrayRuns()
    {
        var launcher = new Launcher();

        Core(launcher, new Probe(), [User1]).Tick(T0);

        Assert.Equal([1u], launcher.Starts);
    }

    [Fact]
    public void NoLaunchWhileATrayRuns()
    {
        var launcher = new Launcher();

        Core(launcher, new Probe(1), [User1]).Tick(T0);

        Assert.Empty(launcher.Starts);
    }

    [Fact]
    public void NoLaunchWhileTheTrayIsHeld()
    {
        var launcher = new Launcher();

        Core(launcher, new Probe(), [User1], held: true).Tick(T0);

        Assert.Empty(launcher.Starts);
    }

    [Fact]
    public void AFailedStartCountsAndWaitsFiveSeconds()
    {
        var launcher = new Launcher { Fail = true };
        var core = Core(launcher, new Probe(), [User1]);

        core.Tick(T0);
        core.Tick(T0 + TimeSpan.FromSeconds(4));
        Assert.Single(launcher.Starts);

        core.Tick(T0 + TimeSpan.FromSeconds(5));
        Assert.Equal(2, launcher.Starts.Count);
    }

    [Fact]
    public void AShortRunThatExitsBacksOff()
    {
        var launcher = new Launcher();
        var core = Core(launcher, new Probe(), [User1]);
        core.Tick(T0);
        launcher.Last!.HasExited = true;

        core.Tick(T0 + TimeSpan.FromMinutes(1));
        Assert.Single(launcher.Starts);

        core.Tick(T0 + TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(5));
        Assert.Equal(2, launcher.Starts.Count);
    }

    [Fact]
    public void AHealthyRunThatExitsRestartsAtOnce()
    {
        var launcher = new Launcher();
        var core = Core(launcher, new Probe(), [User1]);
        core.Tick(T0);
        launcher.Last!.HasExited = true;

        core.Tick(T0 + TimeSpan.FromMinutes(10));

        Assert.Equal(2, launcher.Starts.Count);
    }

    [Fact]
    public void GivesUpAfterFiveFailedStarts()
    {
        var launcher = new Launcher { Fail = true };
        var core = Core(launcher, new Probe(), [User1]);
        var now = T0;
        for (int i = 0; i < 12; i++)
        {
            core.Tick(now);
            now += TimeSpan.FromMinutes(6);
        }

        Assert.Equal(TrayBackoff.MaxFailures, launcher.Starts.Count);
    }

    private sealed class Heartbeat(bool stale) : ITrayHeartbeat
    {
        public bool IsStale(uint session, DateTime now, TimeSpan limit) => stale;
    }

    private sealed class Killer(Probe probe) : ITrayKiller
    {
        public List<uint> Kills { get; } = [];

        public void Kill(uint session)
        {
            Kills.Add(session);
            probe.Running.Remove(session);
        }
    }

    [Fact]
    public void AHungTrayIsKilledAndRelaunched()
    {
        var launcher = new Launcher();
        var probe = new Probe(1);
        var killer = new Killer(probe);
        var core = new TrayWatchdogCore(() => [User1], probe, launcher, () => false, null, new Heartbeat(stale: true), killer);

        core.Tick(T0);
        Assert.Equal([1u], killer.Kills);
        Assert.Empty(launcher.Starts);

        core.Tick(T0 + TimeSpan.FromSeconds(10));
        Assert.Single(launcher.Starts);
    }

    [Fact]
    public void AFreshHeartbeatLeavesTheTrayAlone()
    {
        var launcher = new Launcher();
        var probe = new Probe(1);
        var killer = new Killer(probe);
        var core = new TrayWatchdogCore(() => [User1], probe, launcher, () => false, null, new Heartbeat(stale: false), killer);

        core.Tick(T0);

        Assert.Empty(killer.Kills);
        Assert.Empty(launcher.Starts);
    }

    private sealed class Quits(params uint[] quit) : ITrayQuitGate
    {
        public HashSet<uint> Quit { get; } = [.. quit];
        public List<IEnumerable<uint>> Forgets { get; } = [];

        public bool IsQuit(uint session) => Quit.Contains(session);

        public void ForgetSessionsNotIn(IEnumerable<uint> loggedOn)
        {
            Forgets.Add(loggedOn.ToList());
        }
    }

    [Fact]
    public void NoLaunchWhileTheUserQuitTheTrayInThatSession()
    {
        var launcher = new Launcher();
        var core = new TrayWatchdogCore(() => [User1], new Probe(), launcher, () => false, new Quits(1));

        core.Tick(T0);

        Assert.Empty(launcher.Starts);
    }

    [Fact]
    public void QuitsAreForgottenForSessionsNoLongerLoggedOn()
    {
        var gate = new Quits();
        var core = new TrayWatchdogCore(() => [User1], new Probe(), new Launcher(), () => false, gate);

        core.Tick(T0);

        Assert.Equal([1u], Assert.Single(gate.Forgets));
    }

    [Fact]
    public void SessionThatGoesAwayIsForgotten()
    {
        var launcher = new Launcher { Fail = true };
        var sessions = new List<SessionEntry> { User1 };
        var core = new TrayWatchdogCore(() => sessions, new Probe(), launcher, () => false);
        core.Tick(T0);

        // The session logs off (gone from the list), then a new session with the same id logs on: its failure count is fresh.
        sessions.Clear();
        core.Tick(T0 + TimeSpan.FromSeconds(1));
        sessions.Add(User1);
        core.Tick(T0 + TimeSpan.FromSeconds(1));

        Assert.Equal(2, launcher.Starts.Count);
    }
}
