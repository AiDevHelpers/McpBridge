using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// Unit 2 (timer registry plan): the idle TTL. An owner is dropped when it has been idle for its largest timer TTL.
public sealed class TimerIdleTtlTests
{
    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class NullSink : ITimerSink
    {
        public Task DeliverAsync(string owner, IReadOnlyList<TimerEvent> events, CancellationToken ct) => Task.CompletedTask;
    }

    private static readonly DateTimeOffset Start = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    private static (TimerRegistry Registry, FakeClock Clock) Create()
    {
        var clock = new FakeClock(Start);
        return (new TimerRegistry(clock, new NullSink(), perOwner: 20, total: 200), clock);
    }

    private static TimeSpan Thirty => TimeSpan.FromMinutes(30);

    [Fact]
    public void AStartCountsAsActivity()
    {
        var (registry, clock) = Create();
        registry.Start("owner-a", "one", Thirty, repeat: false, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromMinutes(25));
        registry.Start("owner-a", "two", Thirty, repeat: false, "m", idleTtlMinutes: null);
        clock.Advance(TimeSpan.FromMinutes(25));
        registry.SweepIdle();

        Assert.Equal(2, registry.List("owner-a", touch: false).Timers.Count);
    }

    [Fact]
    public void ACancelCountsAsActivity()
    {
        var (registry, clock) = Create();
        registry.Start("owner-a", "one", Thirty, repeat: false, "m", idleTtlMinutes: null);
        registry.Start("owner-a", "two", Thirty, repeat: false, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromMinutes(25));
        registry.Cancel("owner-a", "one");
        clock.Advance(TimeSpan.FromMinutes(25));
        registry.SweepIdle();

        Assert.Single(registry.List("owner-a", touch: false).Timers);
    }

    [Fact]
    public void ALookWithTouchFalseDoesNotExtendTheOwner()
    {
        var (registry, clock) = Create();
        registry.Start("owner-a", "one", Thirty, repeat: false, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromMinutes(20));
        registry.List("owner-a", touch: false);
        clock.Advance(TimeSpan.FromMinutes(10));
        registry.SweepIdle();

        Assert.Empty(registry.List("owner-a", touch: false).Timers);
    }

    [Fact]
    public void TheOwnerIsKeptUntilTheTtlIsReachedExactly()
    {
        var (registry, clock) = Create();
        registry.Start("owner-a", "one", Thirty, repeat: false, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(59));
        registry.SweepIdle();
        Assert.Single(registry.List("owner-a", touch: false).Timers);

        clock.Advance(TimeSpan.FromSeconds(1));
        registry.SweepIdle();
        Assert.Empty(registry.List("owner-a", touch: false).Timers);
    }

    [Fact]
    public void TheLargestTimerTtlSetsTheOwnersLimit()
    {
        var (registry, clock) = Create();
        registry.Start("owner-a", "short", Thirty, repeat: false, "m", idleTtlMinutes: null);
        registry.Start("owner-a", "long", Thirty, repeat: false, "m", idleTtlMinutes: 120);

        clock.Advance(TimeSpan.FromMinutes(60));
        registry.SweepIdle();

        Assert.Equal(2, registry.List("owner-a", touch: false).Timers.Count);
    }

    [Fact]
    public void CancellingTheLongTimerLowersTheOwnersLimit()
    {
        var (registry, clock) = Create();
        registry.Start("owner-a", "short", Thirty, repeat: false, "m", idleTtlMinutes: null);
        registry.Start("owner-a", "long", Thirty, repeat: false, "m", idleTtlMinutes: 120);
        registry.Cancel("owner-a", "long");

        clock.Advance(TimeSpan.FromMinutes(31));
        registry.SweepIdle();

        Assert.Empty(registry.List("owner-a", touch: false).Timers);
    }

    [Fact]
    public async Task ADroppedOwnersUnreadEventsAreDroppedToo()
    {
        var clock = new FakeClock(Start);
        var registry = new TimerRegistry(clock, new NullSink(), perOwner: 20, total: 200);
        registry.Start("owner-a", "t", TimeSpan.FromSeconds(1), repeat: false, "m", idleTtlMinutes: null);
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        clock.Advance(TimeSpan.FromMinutes(31));
        registry.SweepIdle();

        Assert.Empty(registry.List("owner-a", touch: false).Events);
    }

    [Fact]
    public async Task ATickIsNotActivityAndADroppedRepeatingTimerNeverFiresAgain()
    {
        var clock = new FakeClock(Start);
        var sink = new CountingSink();
        var registry = new TimerRegistry(clock, sink, perOwner: 20, total: 200);
        registry.Start("owner-a", "t", TimeSpan.FromMinutes(5), repeat: true, "m", idleTtlMinutes: null);

        clock.Advance(TimeSpan.FromMinutes(31));
        registry.SweepIdle();
        clock.Advance(TimeSpan.FromMinutes(5));
        await registry.TickAsync(CancellationToken.None);

        Assert.Equal(0, sink.Count);
    }

    private sealed class CountingSink : ITimerSink
    {
        public int Count { get; private set; }

        public Task DeliverAsync(string owner, IReadOnlyList<TimerEvent> events, CancellationToken ct)
        {
            Count++;
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1440)]
    public void TtlAtTheBoundsIsAccepted(int minutes)
    {
        var (registry, _) = Create();

        Assert.True(registry.Start("owner-a", "t", Thirty, repeat: false, "m", idleTtlMinutes: minutes).Ok);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1441)]
    public void TtlOutsideTheBoundsIsRefused(int minutes)
    {
        var (registry, _) = Create();

        Assert.False(registry.Start("owner-a", "t", Thirty, repeat: false, "m", idleTtlMinutes: minutes).Ok);
    }
}
