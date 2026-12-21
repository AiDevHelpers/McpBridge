using System.Text.Json;
using System.Text.Json.Nodes;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Protocol;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// Unit 5 (timer registry plan): events/list, events/poll and events/stream for timer events, routed without the transport.
public sealed class TimerEventsRouteTests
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
    private static readonly TimerEventsOptions Fast = new(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(10));

    // For tests where the client's maxAgeMs or cancel must decide when the stream ends: Fast's 300 ms cap would end it first on a loaded machine.
    private static readonly TimerEventsOptions LongStream = new(TimeSpan.FromMilliseconds(50), TimeSpan.FromMinutes(5), TimeSpan.FromMilliseconds(10));

    private static (TimerRegistry Registry, FakeClock Clock) NewRegistry(int perOwner = 20)
    {
        var clock = new FakeClock(Start);
        return (new TimerRegistry(clock, new NullSink(), perOwner, total: 200), clock);
    }

    private static async Task<(bool Handled, List<JsonRpcMessage> Sent)> Call(string method, JsonNode? parameters, string owner, TimerRegistry registry, TimerEventsOptions? options = null, CancellationToken ct = default)
    {
        var sent = new List<JsonRpcMessage>();
        var handled = await TimerEventsRoute.TryHandleAsync(
            new JsonRpcRequest { Id = new RequestId("1"), Method = method, Params = parameters },
            owner,
            message => { sent.Add(message); return Task.CompletedTask; },
            registry,
            options ?? Fast,
            ct);
        return (handled, sent);
    }

    private static JsonNode Params(string json) => JsonNode.Parse(json)!;

    private static JsonNode? ResultOf(JsonRpcMessage message) => ((JsonRpcResponse)message).Result;

    private static int ErrorCodeOf(JsonRpcMessage message) => ((JsonRpcError)message).Error.Code;

    [Fact]
    public async Task ListDescribesTheTimersEvent()
    {
        var (registry, _) = NewRegistry();

        var (handled, sent) = await Call("events/list", null, "s1", registry);

        Assert.True(handled);
        var descriptor = ResultOf(sent[0])!["events"]![0]!;
        Assert.Equal("timers.fired", descriptor["name"]!.GetValue<string>());
        Assert.Equal("complete", ResultOf(sent[0])!["resultType"]!.GetValue<string>());
    }

    [Fact]
    public async Task APollWithANullCursorStartsFromNowWithNoBacklog()
    {
        var (registry, clock) = NewRegistry();
        registry.Start("s1", "t", TimeSpan.FromSeconds(1), repeat: false, "m", idleTtlMinutes: null);
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        var (_, sent) = await Call("events/poll", Params("""{"name":"timers.fired","cursor":null}"""), "s1", registry);

        Assert.Empty(ResultOf(sent[0])!["events"]!.AsArray());
        Assert.Equal("1", ResultOf(sent[0])!["cursor"]!.GetValue<string>());
    }

    [Fact]
    public async Task APollReturnsEventsAfterTheCursorAndTheSameCursorReplaysThem()
    {
        var (registry, clock) = NewRegistry();
        registry.Start("s1", "a", TimeSpan.FromSeconds(1), repeat: false, "first", idleTtlMinutes: null);
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);
        registry.Start("s1", "b", TimeSpan.FromSeconds(1), repeat: false, "second", idleTtlMinutes: null);
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        var (_, first) = await Call("events/poll", Params("""{"name":"timers.fired","cursor":"0"}"""), "s1", registry);
        var (_, replay) = await Call("events/poll", Params("""{"name":"timers.fired","cursor":"0"}"""), "s1", registry);
        var (_, next) = await Call("events/poll", Params("""{"name":"timers.fired","cursor":"1"}"""), "s1", registry);

        Assert.Equal(2, ResultOf(first[0])!["events"]!.AsArray().Count);
        Assert.Equal("2", ResultOf(first[0])!["cursor"]!.GetValue<string>());
        Assert.Equal(2, ResultOf(replay[0])!["events"]!.AsArray().Count);
        Assert.Single(ResultOf(next[0])!["events"]!.AsArray());
        Assert.Equal("b", ResultOf(next[0])!["events"]![0]!["data"]!["timerId"]!.GetValue<string>());
    }

    [Fact]
    public async Task APollWithAnOldCursorAfterTheLogCapSetsTruncated()
    {
        var (registry, clock) = NewRegistry(perOwner: 100);
        registry.Start("s1", "t", TimeSpan.FromSeconds(1), repeat: true, "m", idleTtlMinutes: null);
        for (var i = 0; i < 60; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await registry.TickAsync(CancellationToken.None);
        }

        var (_, sent) = await Call("events/poll", Params("""{"name":"timers.fired","cursor":"0"}"""), "s1", registry);

        Assert.True(ResultOf(sent[0])!["truncated"]!.GetValue<bool>());
        Assert.Equal(50, ResultOf(sent[0])!["events"]!.AsArray().Count);
    }

    [Fact]
    public async Task TimerListDoesNotConsumeWhatPollReads()
    {
        var (registry, clock) = NewRegistry();
        registry.Start("s1", "t", TimeSpan.FromSeconds(1), repeat: false, "m", idleTtlMinutes: null);
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        registry.List("s1");
        var (_, sent) = await Call("events/poll", Params("""{"name":"timers.fired","cursor":"0"}"""), "s1", registry);

        Assert.Single(ResultOf(sent[0])!["events"]!.AsArray());
    }

    [Fact]
    public async Task APollCursorAheadOfTheLogIsInvalidParams()
    {
        var (registry, _) = NewRegistry();

        var (_, sent) = await Call("events/poll", Params("""{"name":"timers.fired","cursor":"9"}"""), "s1", registry);

        Assert.Equal(-32602, ErrorCodeOf(sent[0]));
    }

    [Fact]
    public async Task AMalformedCursorIsInvalidParams()
    {
        var (registry, _) = NewRegistry();

        var (_, sent) = await Call("events/poll", Params("""{"name":"timers.fired","cursor":"abc"}"""), "s1", registry);

        Assert.Equal(-32602, ErrorCodeOf(sent[0]));
    }

    [Fact]
    public async Task AnUnknownEventNameIsNotFound()
    {
        var (registry, _) = NewRegistry();

        var (_, sent) = await Call("events/poll", Params("""{"name":"other.event","cursor":null}"""), "s1", registry);

        Assert.Equal(-32023, ErrorCodeOf(sent[0]));
    }

    [Fact]
    public async Task AnOwnersPollNeverShowsAnotherOwnersEvents()
    {
        var (registry, clock) = NewRegistry();
        registry.Start("a", "t", TimeSpan.FromSeconds(1), repeat: false, "for-a", idleTtlMinutes: null);
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        var (_, sent) = await Call("events/poll", Params("""{"name":"timers.fired","cursor":"0"}"""), "b", registry);

        Assert.Empty(ResultOf(sent[0])!["events"]!.AsArray());
    }

    [Fact]
    public async Task AStreamSendsActiveThenEventsThenHeartbeatsThenCompletes()
    {
        var (registry, clock) = NewRegistry();
        registry.Start("s1", "t", TimeSpan.FromSeconds(1), repeat: false, "m", idleTtlMinutes: null);
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.TickAsync(CancellationToken.None);

        var (handled, sent) = await Call("events/stream", Params("""{"name":"timers.fired","cursor":"0","heartbeatMs":50,"maxAgeMs":1500}"""), "s1", registry, LongStream);

        Assert.True(handled);
        var methods = sent.OfType<JsonRpcNotification>().Select(n => n.Method).ToList();
        Assert.Equal("notifications/events/active", methods[0]);
        Assert.Contains("notifications/events/event", methods);
        Assert.Contains("notifications/events/heartbeat", methods);
        var last = Assert.IsType<JsonRpcResponse>(sent[^1]);
        Assert.Equal("complete", last.Result!["resultType"]!.GetValue<string>());
    }

    [Fact]
    public async Task AStreamEndsAfterTheMaxAgeTheClientAsked()
    {
        var (registry, _) = NewRegistry();
        var longRun = new TimerEventsOptions(TimeSpan.FromMilliseconds(50), TimeSpan.FromMinutes(5), TimeSpan.FromMilliseconds(10));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var (handled, sent) = await Call("events/stream", Params("""{"name":"timers.fired","cursor":null,"heartbeatMs":50,"maxAgeMs":200}"""), "s1", registry, longRun, cts.Token);

        Assert.True(handled);
        var last = Assert.IsType<JsonRpcResponse>(sent[^1]);
        Assert.Equal("complete", last.Result!["resultType"]!.GetValue<string>());
    }

    [Fact]
    public async Task AClientCancelEndsTheStreamWithNoFinalResponse()
    {
        var (registry, _) = NewRegistry();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var (handled, sent) = await Call("events/stream", Params("""{"name":"timers.fired","cursor":null,"heartbeatMs":50,"maxAgeMs":60000}"""), "s1", registry, LongStream, cts.Token);

        Assert.True(handled);
        Assert.DoesNotContain(sent, m => m is JsonRpcResponse);
    }

    [Fact]
    public async Task AnUnknownEventsMethodIsNotHandled()
    {
        var (registry, _) = NewRegistry();

        var (handled, sent) = await Call("events/subscribe", null, "s1", registry);

        Assert.False(handled);
        Assert.Empty(sent);
    }

    [Fact]
    public void OnlyAClientThatDeclaresTheExtensionIsRouted()
    {
        var declared = new JsonRpcRequest
        {
            Id = new RequestId("1"),
            Method = "events/poll",
            Params = JsonNode.Parse("""{"_meta":{"io.modelcontextprotocol/clientCapabilities":{"extensions":{"io.modelcontextprotocol/events":{}}}}}"""),
        };
        var plain = new JsonRpcRequest { Id = new RequestId("2"), Method = "events/poll", Params = JsonNode.Parse("{}") };

        Assert.True(TimerEventsRoute.ClientDeclares(declared));
        Assert.False(TimerEventsRoute.ClientDeclares(plain));
    }
}
