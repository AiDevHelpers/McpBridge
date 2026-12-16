using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// Unit 4 (timer registry plan): push delivery through a session sink and the tick service.
public sealed class TimerDeliveryTests
{
    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class Recorder
    {
        public List<IReadOnlyList<TimerEvent>> Calls { get; } = [];

        public TimerNotify Notify => (events, _) =>
        {
            Calls.Add(events);
            return Task.CompletedTask;
        };
    }

    private static readonly DateTimeOffset Start = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    private static (TimerRegistry Registry, FakeClock Clock, TimerTickService Ticks) Create(Func<string, TimerNotify?> lookup)
    {
        var clock = new FakeClock(Start);
        var registry = new TimerRegistry(clock, new SessionTimerSink(lookup), perOwner: 20, total: 200);
        return (registry, clock, new TimerTickService(registry));
    }

    [Fact]
    public async Task ADueTimerIsPushedToItsSession()
    {
        var recorder = new Recorder();
        var (registry, clock, ticks) = Create(owner => owner == "s1" ? recorder.Notify : null);
        registry.Start("s1", "build", TimeSpan.FromSeconds(1), repeat: false, "done", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromSeconds(1));
        await ticks.TickOnceAsync(CancellationToken.None);

        Assert.Single(recorder.Calls);
        Assert.Equal("build", recorder.Calls[0][0].TimerId);
    }

    [Fact]
    public async Task AClosedSessionDropsItsTimersWithoutStoppingTheTick()
    {
        var open = new Recorder();
        var closed = (TimerNotify)((_, _) => throw new InvalidOperationException("transport closed"));
        var (registry, clock, ticks) = Create(owner => owner == "gone" ? closed : open.Notify);
        registry.Start("gone", "t", TimeSpan.FromSeconds(1), repeat: true, "m", idleTtlMinutes: null);
        registry.Start("live", "t", TimeSpan.FromSeconds(1), repeat: true, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromSeconds(1));
        await ticks.TickOnceAsync(CancellationToken.None);

        Assert.Empty(registry.List("gone", touch: false).Timers);
        Assert.Single(registry.List("live", touch: false).Timers);
        Assert.Single(open.Calls);
    }

    [Fact]
    public async Task AUnconnectedSessionKeepsItsTimersUntilTheIdleSweep()
    {
        var (registry, clock, ticks) = Create(_ => null);
        registry.Start("s9", "t", TimeSpan.FromSeconds(1), repeat: false, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromSeconds(1));
        await ticks.TickOnceAsync(CancellationToken.None);

        Assert.Single(registry.List("s9", touch: false).Events);
    }

    [Fact]
    public async Task AStdioOwnerIsNotPushedToAndKeepsItsEventsForTimerList()
    {
        var asked = false;
        var (registry, clock, ticks) = Create(_ =>
        {
            asked = true;
            return null;
        });
        registry.Start(string.Empty, "t", TimeSpan.FromSeconds(1), repeat: false, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromSeconds(1));
        await ticks.TickOnceAsync(CancellationToken.None);

        Assert.False(asked);
        Assert.Single(registry.List(string.Empty).Events);
    }

    [Fact]
    public async Task ATransientSendFailureKeepsTheTimersAndTheTickRuns()
    {
        var failing = (TimerNotify)((_, _) => throw new IOException("blip"));
        var (registry, clock, ticks) = Create(_ => failing);
        registry.Start("s1", "t", TimeSpan.FromSeconds(1), repeat: true, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromSeconds(1));
        await ticks.TickOnceAsync(CancellationToken.None);

        Assert.Single(registry.List("s1", touch: false).Timers);
    }

    [Fact]
    public void ThePayloadNamesTheFiredTimersAndNotTheirMessages()
    {
        var events = new List<TimerEvent> { new("a", "secret text", DateTimeOffset.UnixEpoch), new("b", "more", DateTimeOffset.UnixEpoch) };

        var payload = TimerNotifications.Payload(events);

        Assert.Equal("timers.fired", payload.GetProperty("kind").GetString());
        Assert.Equal(["a", "b"], payload.GetProperty("timerIds").EnumerateArray().Select(e => e.GetString()));
        Assert.DoesNotContain("secret text", payload.GetRawText());
    }
}
