using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class BrokerWatchdogTests
{
    private sealed class Ensure(BrokerSessionResult result)
    {
        public int Calls { get; private set; }

        public Task<BrokerSessionResult> Call(CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task WithBrokerAtLogonOffTheTrayAsksNothing()
    {
        var ensure = new Ensure(new BrokerSessionResult(true, "answering"));
        var watchdog = new BrokerWatchdog(ensure.Call, isEnabled: () => false, isAdministrator: () => true);

        var result = await watchdog.RunOnceAsync(CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, ensure.Calls);
    }

    [Fact]
    public async Task AnAdministratorWithBrokerAtLogonOnIsAskedOnce()
    {
        var ensure = new Ensure(new BrokerSessionResult(true, "answering"));
        var watchdog = new BrokerWatchdog(ensure.Call, () => true, () => true);

        var first = await watchdog.RunOnceAsync(CancellationToken.None);
        var second = await watchdog.RunOnceAsync(CancellationToken.None);

        Assert.True(first!.Ok);
        Assert.Null(second);
        Assert.Equal(1, ensure.Calls);
    }

    [Fact]
    public async Task ADeclinedPromptIsNotAskedAgainInThisTrayProcess()
    {
        var ensure = new Ensure(new BrokerSessionResult(false, "declined", Declined: true));
        var watchdog = new BrokerWatchdog(ensure.Call, () => true, () => true);

        await watchdog.RunOnceAsync(CancellationToken.None);
        var again = await watchdog.RunOnceAsync(CancellationToken.None);

        Assert.Null(again);
        Assert.Equal(1, ensure.Calls);
    }

    [Fact]
    public async Task ASilentBrokerIsNotRetriedInThisTrayProcess()
    {
        var ensure = new Ensure(new BrokerSessionResult(false, "did not answer"));
        var watchdog = new BrokerWatchdog(ensure.Call, () => true, () => true);

        await watchdog.RunOnceAsync(CancellationToken.None);
        await watchdog.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, ensure.Calls);
    }

    [Fact]
    public async Task AStandardAccountIsNeverAskedEvenWithBrokerAtLogonOn()
    {
        var ensure = new Ensure(new BrokerSessionResult(true, "answering"));
        var watchdog = new BrokerWatchdog(ensure.Call, () => true, isAdministrator: () => false);

        var result = await watchdog.RunOnceAsync(CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, ensure.Calls);
    }

    [Fact]
    public async Task TurningItOnLaterAppliesAtTheNextTrayStartNotThisOne()
    {
        var ensure = new Ensure(new BrokerSessionResult(true, "answering"));
        var enabled = false;
        var watchdog = new BrokerWatchdog(ensure.Call, () => enabled, () => true);

        await watchdog.RunOnceAsync(CancellationToken.None);
        enabled = true;
        var later = await watchdog.RunOnceAsync(CancellationToken.None);

        Assert.Null(later);
        Assert.Equal(0, ensure.Calls);
    }
}
