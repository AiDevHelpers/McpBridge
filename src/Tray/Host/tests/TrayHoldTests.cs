using AiDevHelpers.Helpers.WindowsSession;
using AiDevHelpers.Updates;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class TrayHoldTests
{
    private sealed class Mcp : IMcpProcessControl
    {
        public int Holds { get; private set; }
        public int Releases { get; private set; }

        public void Hold() => Holds++;

        public void Release() => Releases++;

        public Task<bool> WaitUntilStoppedAsync(TimeSpan timeout, CancellationToken ct) => Task.FromResult(true);
    }

    [Fact]
    public void HoldingTheTrayStopsTheWatchdogFromLaunching()
    {
        var hold = new TrayHold();
        var launcher = new FakeLauncher();
        var core = new TrayWatchdogCore(() => [new SessionEntry(1, 0, HasUser: true)], new NoTray(), launcher, () => hold.IsHeld);

        hold.Hold();
        core.Tick(DateTime.UtcNow);
        Assert.Empty(launcher.Starts);

        hold.Release();
        core.Tick(DateTime.UtcNow);
        Assert.Single(launcher.Starts);
    }

    [Fact]
    public void TheUpdateStillHoldsMcpHttp()
    {
        var mcp = new Mcp();
        var control = new UpdateHold(mcp, new TrayUpdateControl(() => [], new ProbeSet(), new NoStop(), new TrayHold()));

        control.Hold();

        Assert.Equal(1, mcp.Holds);
    }

    [Fact]
    public void UpdateHoldsTheTrayAndReleasesIt()
    {
        var tray = new TrayUpdateControl(() => [], new ProbeSet(), new NoStop(), new TrayHold());
        var control = new UpdateHold(new Mcp(), tray);

        control.Hold();
        Assert.True(tray.IsHeld);

        control.Release();
        Assert.False(tray.IsHeld);
    }

    [Fact]
    public void HoldStopsTheTrayInEachLoggedOnSession()
    {
        var probe = new ProbeSet(1, 2);
        var killer = new StopKiller(probe);
        var control = new TrayUpdateControl(() => [new SessionEntry(1, 0, HasUser: true), new SessionEntry(2, 0, HasUser: true)], probe, killer, new TrayHold());

        control.Hold();

        Assert.Equal([1u, 2u], killer.Kills);
        Assert.True(control.IsHeld);
    }

    [Fact]
    public async Task WaitCompletesOnceNoTrayRuns()
    {
        var probe = new ProbeSet(1);
        var control = new TrayUpdateControl(() => [new SessionEntry(1, 0, HasUser: true)], probe, new StopKiller(probe), new TrayHold());
        control.Hold();

        Assert.True(await control.WaitUntilStoppedAsync(TimeSpan.FromSeconds(1), CancellationToken.None));
    }

    [Fact]
    public async Task WaitFailsWhileATrayKeepsRunning()
    {
        var probe = new ProbeSet(1);
        var control = new TrayUpdateControl(() => [new SessionEntry(1, 0, HasUser: true)], probe, new NoStop(), new TrayHold());
        control.Hold();

        Assert.False(await control.WaitUntilStoppedAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None));
    }

    [Fact]
    public async Task TheUpdateWaitsForTheTrayAsWellAsMcp()
    {
        var probe = new ProbeSet(1);
        var tray = new TrayUpdateControl(() => [new SessionEntry(1, 0, HasUser: true)], probe, new NoStop(), new TrayHold());
        var update = new UpdateHold(new Mcp(), tray);

        update.Hold();

        Assert.False(await update.WaitUntilStoppedAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None));
    }

    private sealed class ProbeSet(params uint[] running) : ITrayProbe
    {
        public HashSet<uint> Running { get; } = [.. running];

        public bool IsRunning(uint session) => Running.Contains(session);
    }

    private sealed class StopKiller(ProbeSet probe) : ITrayKiller
    {
        public List<uint> Kills { get; } = [];

        public void Kill(uint session)
        {
            Kills.Add(session);
            probe.Running.Remove(session);
        }
    }

    private sealed class NoStop : ITrayKiller
    {
        public void Kill(uint session)
        {
        }
    }

    private sealed class FakeLauncher : ITrayLauncher
    {
        public List<uint> Starts { get; } = [];

        public ITrayHandle? Start(uint session)
        {
            Starts.Add(session);
            return new Handle();
        }

        private sealed class Handle : ITrayHandle
        {
            public bool HasExited => false;
        }
    }

    private sealed class NoTray : ITrayProbe
    {
        public bool IsRunning(uint session) => false;
    }
}
