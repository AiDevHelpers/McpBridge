using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// Unit 3 (timer registry plan): the timer_start, timer_cancel and timer_list tools, in the "timers" category.
public sealed class TimerToolsTests
{
    private sealed class NullSink : ITimerSink
    {
        public Task DeliverAsync(string owner, IReadOnlyList<TimerEvent> events, CancellationToken ct) => Task.CompletedTask;
    }

    private static TimerRegistry NewRegistry() => new(TimeProvider.System, new NullSink(), perOwner: 20, total: 200);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void TwoSessionsWithOneOwnerKeySeeTheSameTimers()
    {
        var registry = NewRegistry();
        TimerToolCore.Start(registry, "key-abc", "build", 30, repeat: false, "done", idleTtlMinutes: null);

        var listed = Parse(TimerToolCore.List(registry, "key-abc")).GetProperty("timers").EnumerateArray().ToList();

        Assert.Single(listed);
        Assert.Equal("build", listed[0].GetProperty("id").GetString());
        Assert.Empty(Parse(TimerToolCore.List(registry, "other-key")).GetProperty("timers").EnumerateArray());
    }

    [Fact]
    public void StartReturnsTheIdAndTheTimerIsListed()
    {
        var registry = NewRegistry();

        var reply = Parse(TimerToolCore.Start(registry, "s1", "build", 30, repeat: false, "done", idleTtlMinutes: null));

        Assert.True(reply.GetProperty("ok").GetBoolean());
        Assert.Equal("build", reply.GetProperty("id").GetString());
        Assert.Single(Parse(TimerToolCore.List(registry, "s1")).GetProperty("timers").EnumerateArray());
    }

    [Fact]
    public void StartRefusesAnOutOfRangeDurationWithAnErrorCode()
    {
        var reply = Parse(TimerToolCore.Start(NewRegistry(), "s1", "build", 0, repeat: false, "done", idleTtlMinutes: null));

        Assert.False(reply.GetProperty("ok").GetBoolean());
        Assert.Equal("bad_duration", reply.GetProperty("error").GetString());
    }

    [Fact]
    public void CancelIsOwnerOnly()
    {
        var registry = NewRegistry();
        TimerToolCore.Start(registry, "s1", "build", 30, repeat: false, "done", idleTtlMinutes: null);

        Assert.False(Parse(TimerToolCore.Cancel(registry, "s2", "build")).GetProperty("ok").GetBoolean());
        Assert.True(Parse(TimerToolCore.Cancel(registry, "s1", "build")).GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task ListReturnsFiredEventsAndClearsThem()
    {
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        var registry = new TimerRegistry(clock, new NullSink(), perOwner: 20, total: 200);
        TimerToolCore.Start(registry, "s1", "t", 1, repeat: false, "ping", idleTtlMinutes: null);
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        var first = Parse(TimerToolCore.List(registry, "s1")).GetProperty("events");
        var second = Parse(TimerToolCore.List(registry, "s1")).GetProperty("events");

        Assert.Equal("ping", first[0].GetProperty("message").GetString());
        Assert.Empty(second.EnumerateArray());
    }

    [Fact]
    public void TheToolsAreInTheTimersCategoryAndNotDangerous()
    {
        foreach (var name in new[] { "timer_start", "timer_cancel", "timer_list" })
        {
            Assert.Equal("timers", ToolCatalog.CategoryOf(name));
            Assert.False(ToolCatalog.IsDangerous(name));
        }

        Assert.Contains("timers", ToolCatalog.Categories);
    }

    [Fact]
    public void APausedServerRefusesTheTimerTools()
    {
        var paused = new ControlState(ServerControl.Paused, "maintenance", DateTime.UtcNow);

        Assert.NotNull(ServerControlGate.Refusal("timer_start", paused));
        Assert.NotNull(ServerControlGate.Refusal("timer_list", paused));
        Assert.Null(ServerControlGate.Refusal("timer_start", new ControlState(ServerControl.Running, null, DateTime.UtcNow)));
    }

    [Fact]
    public void ADenyPolicyForTheTimersCategoryRefusesTheTimerTools()
    {
        Assert.True(ToolPolicy.TryParse("""{"categories":{"timers":"deny"}}""", out var policy, out _));

        Assert.Equal(PolicyDecision.Refuse, policy!.Decide("timer_start"));
        Assert.Equal(PolicyDecision.Refuse, policy.Decide("timer_list"));
        Assert.Equal(PolicyDecision.Allow, ToolPolicy.Defaults.Decide("timer_start"));
    }

    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
