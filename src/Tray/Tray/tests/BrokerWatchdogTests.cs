using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class BrokerWatchdogTests
{
    [Fact]
    public async Task Each_tick_checks_the_broker_while_it_answers()
    {
        var calls = 0;
        var watchdog = new BrokerWatchdog(_ =>
        {
            calls++;
            return Task.FromResult(new BrokerSessionResult(true, "answering"));
        });

        await watchdog.TickAsync(CancellationToken.None);
        await watchdog.TickAsync(CancellationToken.None);

        Assert.Equal(2, calls);
        Assert.False(watchdog.GaveUp);
    }

    [Fact]
    public async Task A_declined_prompt_stops_the_watchdog_until_the_next_tray_start()
    {
        var calls = 0;
        var watchdog = new BrokerWatchdog(_ =>
        {
            calls++;
            return Task.FromResult(new BrokerSessionResult(false, "declined", Declined: true));
        });

        await watchdog.TickAsync(CancellationToken.None);
        await watchdog.TickAsync(CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.True(watchdog.GaveUp);
    }

    [Fact]
    public async Task A_silent_broker_is_retried_on_the_next_tick()
    {
        var calls = 0;
        var watchdog = new BrokerWatchdog(_ =>
        {
            calls++;
            return Task.FromResult(new BrokerSessionResult(false, "did not answer"));
        });

        await watchdog.TickAsync(CancellationToken.None);
        await watchdog.TickAsync(CancellationToken.None);

        Assert.Equal(2, calls);
        Assert.False(watchdog.GaveUp);
    }

    [Fact]
    public async Task With_run_at_login_off_the_watchdog_asks_nothing()
    {
        var calls = 0;
        var watchdog = new BrokerWatchdog(_ =>
        {
            calls++;
            return Task.FromResult(new BrokerSessionResult(true, "answering"));
        }, isEnabled: () => false);

        var result = await watchdog.TickAsync(CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, calls);
        Assert.False(watchdog.GaveUp);
    }

    [Fact]
    public async Task Turning_run_at_login_on_lets_the_next_tick_start_the_broker()
    {
        var calls = 0;
        var enabled = false;
        var watchdog = new BrokerWatchdog(_ =>
        {
            calls++;
            return Task.FromResult(new BrokerSessionResult(true, "answering"));
        }, isEnabled: () => enabled);

        await watchdog.TickAsync(CancellationToken.None);
        enabled = true;
        await watchdog.TickAsync(CancellationToken.None);

        Assert.Equal(1, calls);
    }
}
