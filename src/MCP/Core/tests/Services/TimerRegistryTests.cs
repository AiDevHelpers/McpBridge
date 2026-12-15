using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// Unit 1 (timer registry plan): the registry core. Time comes from TimeProvider, sends go through ITimerSink.
public sealed class TimerRegistryTests
{
    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeSink : ITimerSink
    {
        public List<(string Owner, IReadOnlyList<TimerEvent> Events)> Deliveries { get; } = [];

        public Exception? Failure { get; set; }

        public Task DeliverAsync(string owner, IReadOnlyList<TimerEvent> events, CancellationToken ct)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Deliveries.Add((owner, events));
            return Task.CompletedTask;
        }
    }

    private static readonly DateTimeOffset Start = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    private static (TimerRegistry Registry, FakeClock Clock, FakeSink Sink) Create(int perOwner = 20, int total = 200)
    {
        var clock = new FakeClock(Start);
        var sink = new FakeSink();
        return (new TimerRegistry(clock, sink, perOwner, total), clock, sink);
    }

    [Fact]
    public void StartReturnsTheIdAndDuplicateIdIsRefusedForTheSameOwner()
    {
        var (registry, _, _) = Create();

        var first = registry.Start("owner-a", "build", TimeSpan.FromSeconds(30), repeat: false, "done", idleTtlMinutes: null);
        var second = registry.Start("owner-a", "build", TimeSpan.FromSeconds(30), repeat: false, "done", idleTtlMinutes: null);

        Assert.True(first.Ok);
        Assert.Equal("build", first.Id);
        Assert.False(second.Ok);
    }

    [Fact]
    public void TheSameIdIsAllowedForAnotherOwner()
    {
        var (registry, _, _) = Create();

        Assert.True(registry.Start("owner-a", "build", TimeSpan.FromSeconds(30), repeat: false, "a", idleTtlMinutes: null).Ok);
        Assert.True(registry.Start("owner-b", "build", TimeSpan.FromSeconds(30), repeat: false, "b", idleTtlMinutes: null).Ok);
    }

    [Fact]
    public void CancelIsOwnerOnly()
    {
        var (registry, _, _) = Create();
        registry.Start("owner-a", "build", TimeSpan.FromSeconds(30), repeat: false, "a", idleTtlMinutes: null);

        Assert.False(registry.Cancel("owner-b", "build").Ok);
        Assert.True(registry.Cancel("owner-a", "build").Ok);
        Assert.Empty(registry.List("owner-a").Timers);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1801)]
    public void DurationOutsideOneToEighteenHundredSecondsIsRefused(int seconds)
    {
        var (registry, _, _) = Create();

        Assert.False(registry.Start("owner-a", "t", TimeSpan.FromSeconds(seconds), repeat: false, "m", idleTtlMinutes: null).Ok);
    }

    [Fact]
    public void RepeatIntervalBelowOneSecondIsRefused()
    {
        var (registry, _, _) = Create();

        Assert.False(registry.Start("owner-a", "t", TimeSpan.FromMilliseconds(500), repeat: true, "m", idleTtlMinutes: null).Ok);
    }

    [Fact]
    public void PerSessionCapIsEnforced()
    {
        var (registry, _, _) = Create(perOwner: 2, total: 200);
        registry.Start("owner-a", "1", TimeSpan.FromSeconds(30), repeat: false, "m", idleTtlMinutes: null);
        registry.Start("owner-a", "2", TimeSpan.FromSeconds(30), repeat: false, "m", idleTtlMinutes: null);

        Assert.False(registry.Start("owner-a", "3", TimeSpan.FromSeconds(30), repeat: false, "m", idleTtlMinutes: null).Ok);
        Assert.True(registry.Start("owner-b", "1", TimeSpan.FromSeconds(30), repeat: false, "m", idleTtlMinutes: null).Ok);
    }

    [Fact]
    public void TotalCapIsEnforced()
    {
        var (registry, _, _) = Create(perOwner: 20, total: 2);
        registry.Start("owner-a", "1", TimeSpan.FromSeconds(30), repeat: false, "m", idleTtlMinutes: null);
        registry.Start("owner-b", "1", TimeSpan.FromSeconds(30), repeat: false, "m", idleTtlMinutes: null);

        Assert.False(registry.Start("owner-c", "1", TimeSpan.FromSeconds(30), repeat: false, "m", idleTtlMinutes: null).Ok);
    }

    [Fact]
    public async Task OneShotFiresOnceAndIsRemoved()
    {
        var (registry, clock, sink) = Create();
        registry.Start("owner-a", "t", TimeSpan.FromSeconds(10), repeat: false, "ping", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromSeconds(10));
        await registry.TickAsync(CancellationToken.None);
        await registry.TickAsync(CancellationToken.None);

        Assert.Single(sink.Deliveries);
        Assert.Equal("ping", sink.Deliveries[0].Events[0].Message);
        Assert.Empty(registry.List("owner-a").Timers);
    }

    [Fact]
    public async Task RepeatingTimerFiresAgainAfterEachIntervalWithNoCatchUp()
    {
        var (registry, clock, sink) = Create();
        registry.Start("owner-a", "t", TimeSpan.FromSeconds(5), repeat: true, "tick", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromSeconds(5));
        await registry.TickAsync(CancellationToken.None);

        // A long gap: one event for the missed ticks, not one per missed interval.
        clock.Advance(TimeSpan.FromSeconds(50));
        await registry.TickAsync(CancellationToken.None);

        Assert.Equal(2, sink.Deliveries.Count);
        Assert.Single(sink.Deliveries[1].Events);
        Assert.Single(registry.List("owner-a").Timers);
    }

    [Fact]
    public async Task EventQueueIsCappedAtFiftyPerOwnerAndDropsTheOldest()
    {
        var (registry, clock, _) = Create();
        registry.Start("owner-a", "t", TimeSpan.FromSeconds(1), repeat: true, "tick", idleTtlMinutes: null);

        for (var i = 0; i < 60; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await registry.TickAsync(CancellationToken.None);
        }

        var events = registry.List("owner-a").Events;
        Assert.Equal(50, events.Count);
    }

    [Fact]
    public async Task ListReturnsOnlyTheCallersTimersAndEvents()
    {
        var (registry, clock, _) = Create();
        registry.Start("owner-a", "a", TimeSpan.FromSeconds(1), repeat: false, "for-a", idleTtlMinutes: null);
        registry.Start("owner-b", "b", TimeSpan.FromSeconds(1), repeat: false, "for-b", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        var listing = registry.List("owner-a");
        Assert.Single(listing.Events);
        Assert.Equal("for-a", listing.Events[0].Message);
        Assert.DoesNotContain(listing.Timers, t => t.Id == "b");
    }

    [Fact]
    public async Task ReadingEventsClearsThem()
    {
        var (registry, clock, _) = Create();
        registry.Start("owner-a", "t", TimeSpan.FromSeconds(1), repeat: false, "m", idleTtlMinutes: null);
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        Assert.Single(registry.List("owner-a").Events);
        Assert.Empty(registry.List("owner-a").Events);
    }

    [Fact]
    public async Task ATransientSendFailureKeepsTheOwnersTimers()
    {
        var (registry, clock, sink) = Create();
        registry.Start("owner-a", "t", TimeSpan.FromSeconds(1), repeat: true, "m", idleTtlMinutes: null);
        sink.Failure = new IOException("transient");

        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        Assert.Single(registry.List("owner-a").Timers);
    }

    [Fact]
    public async Task ADisposedOwnerLosesItsTimers()
    {
        var (registry, clock, sink) = Create();
        registry.Start("owner-a", "t", TimeSpan.FromSeconds(1), repeat: true, "m", idleTtlMinutes: null);
        sink.Failure = new ObjectDisposedException("session");

        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        Assert.Empty(registry.List("owner-a").Timers);
    }

    [Fact]
    public void IdleOwnerIsDroppedAfterItsTtlWithoutActivity()
    {
        var (registry, clock, _) = Create();
        registry.Start("owner-a", "t", TimeSpan.FromMinutes(30), repeat: false, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(59));
        registry.SweepIdle();
        Assert.Single(registry.List("owner-a", touch: false).Timers);

        clock.Advance(TimeSpan.FromSeconds(1));
        registry.SweepIdle();
        Assert.Empty(registry.List("owner-a", touch: false).Timers);
    }

    [Fact]
    public void AListCallCountsAsActivityAndKeepsTheOwnerAlive()
    {
        var (registry, clock, _) = Create();
        registry.Start("owner-a", "t", TimeSpan.FromMinutes(30), repeat: false, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromMinutes(20));
        registry.List("owner-a");
        clock.Advance(TimeSpan.FromMinutes(20));
        registry.SweepIdle();

        Assert.Single(registry.List("owner-a", touch: false).Timers);
    }

    [Fact]
    public void ATimerCanRaiseItsIdleTtlUpToTwentyFourHours()
    {
        var (registry, clock, _) = Create();
        var raised = registry.Start("owner-a", "t", TimeSpan.FromMinutes(30), repeat: false, "m", idleTtlMinutes: 600);
        var above = registry.Start("owner-b", "t", TimeSpan.FromMinutes(30), repeat: false, "m", idleTtlMinutes: 1441);

        Assert.True(raised.Ok);
        Assert.False(above.Ok);

        clock.Advance(TimeSpan.FromMinutes(31));
        registry.SweepIdle();
        Assert.Single(registry.List("owner-a", touch: false).Timers);
    }
}
