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
        var control = new UpdateHold(mcp, new TrayHold());

        control.Hold();

        Assert.Equal(1, mcp.Holds);
    }

    [Fact]
    public void UpdateHoldsTheTrayAndReleasesIt()
    {
        var tray = new TrayHold();
        var control = new UpdateHold(new Mcp(), tray);

        control.Hold();
        Assert.True(tray.IsHeld);

        control.Release();
        Assert.False(tray.IsHeld);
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
