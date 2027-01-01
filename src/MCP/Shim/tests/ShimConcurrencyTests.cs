using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

// The shim reads the client's lines while a call runs, so a cancel, a ping or a second call is not stuck behind the first.
public sealed class ShimConcurrencyTests
{
    private static readonly Uri Endpoint = new("http://127.0.0.1:5058/mcp");
    private const string Call1 = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\"}";
    private const string Call2 = "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\"}";
    private const string InitializeNamed = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"claude-code\"}}}";

    [Fact]
    public async Task ASecondCallCompletesWhileTheFirstIsStillRunning()
    {
        var gate = new TaskCompletionSource();
        var secondDone = new TaskCompletionSource();
        var input = new StringReader(Call1 + "\n" + Call2 + "\n");

        var pump = StdioPump.RunAsync(
            input,
            async (line, write, _) =>
            {
                if (line == Call1)
                {
                    await gate.Task;
                    return;
                }

                await write("reply-2");
                secondDone.TrySetResult();
            },
            _ => Task.CompletedTask,
            CancellationToken.None);

        var finished = await Task.WhenAny(secondDone.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(secondDone.Task, finished);

        gate.TrySetResult();
        await pump.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ACancelWhileACallRunsReachesTheForwarder()
    {
        const string cancel = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":1}}";
        var gate = new TaskCompletionSource();
        var cancelSeen = new TaskCompletionSource();
        var input = new StringReader(Call1 + "\n" + cancel + "\n");

        var pump = StdioPump.RunAsync(
            input,
            (line, write, _) =>
            {
                if (line == Call1)
                {
                    return gate.Task;
                }

                cancelSeen.TrySetResult();
                return Task.CompletedTask;
            },
            _ => Task.CompletedTask,
            CancellationToken.None);

        var finished = await Task.WhenAny(cancelSeen.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(cancelSeen.Task, finished);

        gate.TrySetResult();
        await pump.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task AnEndOfInputWithACallThatNeverAnswersStillFinishes()
    {
        var input = new StringReader(Call1 + "\n");

        var pump = StdioPump.RunAsync(
            input,
            (_, _, token) => Task.Delay(Timeout.Infinite, token),
            _ => Task.CompletedTask,
            CancellationToken.None,
            TimeSpan.FromMilliseconds(200));

        await pump.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task RepliesFromConcurrentCallsAreWrittenOneAtATime()
    {
        var inWrite = 0;
        var overlapped = false;
        var input = new StringReader(Call1 + "\n" + Call2 + "\n");

        await StdioPump.RunAsync(
            input,
            async (line, write, _) =>
            {
                await write(line + "-a");
                await write(line + "-b");
            },
            async reply =>
            {
                if (Interlocked.Increment(ref inWrite) > 1)
                {
                    overlapped = true;
                }

                await Task.Delay(20);
                Interlocked.Decrement(ref inWrite);
            },
            CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(overlapped);
    }

    [Fact]
    public async Task AFailingCallGetsAnErrorForItsIdAndTheOthersStillComplete()
    {
        var replies = new List<string>();
        var input = new StringReader(Call1 + "\n" + Call2 + "\n");

        await StdioPump.RunAsync(
            input,
            (line, write, _) => line == Call1
                ? throw new IOException("vault locked")
                : write("reply-2"),
            reply => { lock (replies) { replies.Add(reply); } return Task.CompletedTask; },
            CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Contains(replies, r => r == "reply-2");
        Assert.Contains(replies, r => r.Contains("\"id\":1", StringComparison.Ordinal) && r.Contains("\"error\"", StringComparison.Ordinal) && r.Contains("vault locked", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheHandshakeIsForwardedBeforeAnyLaterLine()
    {
        var initializeReleased = new TaskCompletionSource();
        var order = new List<string>();
        var input = new StringReader(InitializeNamed + "\n" + Call2 + "\n");

        var pump = StdioPump.RunAsync(
            input,
            async (line, write, _) =>
            {
                lock (order) { order.Add(line == InitializeNamed ? "initialize-start" : "call-2"); }
                if (line == InitializeNamed)
                {
                    await initializeReleased.Task;
                    lock (order) { order.Add("initialize-done"); }
                }
            },
            _ => Task.CompletedTask,
            CancellationToken.None);

        await Task.Delay(100);
        Assert.Equal(["initialize-start"], order);

        initializeReleased.TrySetResult();
        await pump.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["initialize-start", "initialize-done", "call-2"], order);
    }

    [Fact]
    public async Task ATwoCallsThatBothGetA401AskForOneApprovalAndBothSucceed()
    {
        var handler = new RejectingUntilApproved();
        var tokens = new Tokens("stale", "fresh");
        var relay = new McpRelay(new HttpClient(handler), Endpoint, tokens);

        await relay.ForwardAsync(InitializeNamed, CancellationToken.None);
        var first = relay.ForwardAsync(Call1, CancellationToken.None);
        var second = relay.ForwardAsync(Call2, CancellationToken.None);
        var replies = (await Task.WhenAll(first, second)).SelectMany(r => r).ToList();

        Assert.Equal(1, tokens.Reauthorizations);
        Assert.Equal(2, replies.Count);
        Assert.All(replies, reply => Assert.DoesNotContain("\"error\"", reply, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACancelThatArrivesDuringAnApprovalStopsTheRetry()
    {
        var server = new CallCountingServer();
        var approval = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var tokens = new GatedTokens(approval, started);
        var relay = new McpRelay(new HttpClient(server), Endpoint, tokens);

        await relay.ForwardAsync(InitializeNamed, CancellationToken.None);
        var call = relay.ForwardAsync(Call1, CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        const string cancel = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":1}}";
        await relay.ForwardAsync(cancel, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        approval.TrySetResult();
        var replies = await call.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(replies);
        Assert.Equal(0, server.ToolCallsWithApproval);
    }

    [Fact]
    public async Task ATwoCallsThatBothGetA404ReplayTheInitializeOnce()
    {
        var server = new ForgettingServer();
        var relay = new McpRelay(new HttpClient(server), Endpoint, new NoTokens());

        await relay.ForwardAsync(InitializeNamed, CancellationToken.None);
        var first = relay.ForwardAsync(Call1, CancellationToken.None);
        var second = relay.ForwardAsync(Call2, CancellationToken.None);
        var replies = (await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5))).SelectMany(r => r).ToList();

        Assert.Equal(1, server.Replays);
        Assert.Equal(2, replies.Count);
        Assert.All(replies, reply => Assert.DoesNotContain("\"error\"", reply, StringComparison.Ordinal));
    }

    /// <summary>Forgets its session once: both calls on the old id are answered 404 at the same time, and the initialize replay opens a new one.</summary>
    private sealed class ForgettingServer : HttpMessageHandler
    {
        private readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _initializes;
        private int _stale;
        private int _replays;

        public int Replays => _replays;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (body.Contains("\"initialize\"", StringComparison.Ordinal))
            {
                var session = Interlocked.Increment(ref _initializes) == 1 ? "session-1" : "session-2";
                if (session == "session-2")
                {
                    Interlocked.Increment(ref _replays);
                }

                var ok = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}", Encoding.UTF8, "application/json") };
                ok.Headers.Add("Mcp-Session-Id", session);
                return ok;
            }

            if (!body.Contains("\"id\"", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.Accepted);
            }

            if (request.Headers.TryGetValues("Mcp-Session-Id", out var ids) && ids.First() == "session-1")
            {
                // Both stale calls reach the server before either is answered.
                if (Interlocked.Increment(ref _stale) == 2)
                {
                    _bothArrived.TrySetResult();
                }

                await _bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}", Encoding.UTF8, "application/json") };
        }
    }

    private sealed class NoTokens : ITokenSource
    {
        public Task<string?> AccessTokenAsync(CancellationToken ct) => Task.FromResult<string?>(null);

        public Task<bool> ReauthorizeAsync(string? callerName, CancellationToken ct) => Task.FromResult(false);
    }

    /// <summary>Answers initialize and notifications; refuses a call until the approved token is sent, and counts calls that carry it.</summary>
    private sealed class CallCountingServer : HttpMessageHandler
    {
        private int _toolCallsWithApproval;

        public int ToolCallsWithApproval => _toolCallsWithApproval;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (body.Contains("\"initialize\"", StringComparison.Ordinal))
            {
                var ok = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}", Encoding.UTF8, "application/json") };
                ok.Headers.Add("Mcp-Session-Id", "session-1");
                return ok;
            }

            if (!body.Contains("\"id\"", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.Accepted);
            }

            if (request.Headers.Authorization?.Parameter != "fresh")
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            Interlocked.Increment(ref _toolCallsWithApproval);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}", Encoding.UTF8, "application/json") };
        }
    }

    /// <summary>Holds the approval until the test releases it, and says when it has started.</summary>
    private sealed class GatedTokens(TaskCompletionSource approval, TaskCompletionSource started) : ITokenSource
    {
        private string? _current = "stale";

        public Task<string?> AccessTokenAsync(CancellationToken ct) => Task.FromResult(_current);

        public async Task<bool> ReauthorizeAsync(string? callerName, CancellationToken ct)
        {
            started.TrySetResult();
            await approval.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            _current = "fresh";
            return true;
        }
    }

    [Fact]
    public void TheShimDoesNotCutOffARunningCall()
        => Assert.Equal(Timeout.InfiniteTimeSpan, ShimHttp.Create().Timeout);

    /// <summary>A server that takes a moment to answer and refuses every call until the token is the approved one.</summary>
    private sealed class RejectingUntilApproved : HttpMessageHandler
    {
        private readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _stale;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (!body.Contains("\"initialize\"", StringComparison.Ordinal) && request.Headers.Authorization?.Parameter != "fresh")
            {
                // Both stale requests reach the server before either is answered, so both see the 401.
                if (Interlocked.Increment(ref _stale) == 2)
                {
                    _bothArrived.TrySetResult();
                }

                await _bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
            if (body.Contains("\"initialize\"", StringComparison.Ordinal))
            {
                var ok = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}", Encoding.UTF8, "application/json") };
                ok.Headers.Add("Mcp-Session-Id", "session-1");
                return ok;
            }

            if (request.Headers.Authorization?.Parameter != "fresh")
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"jsonrpc\":\"2.0\",\"result\":{}}", Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Tokens(string current, string afterApproval) : ITokenSource
    {
        private string _current = current;

        public int Reauthorizations { get; private set; }

        public Task<string?> AccessTokenAsync(CancellationToken ct) => Task.FromResult<string?>(_current);

        public Task<bool> ReauthorizeAsync(string? callerName, CancellationToken ct)
        {
            Reauthorizations++;
            _current = afterApproval;
            return Task.FromResult(true);
        }
    }
}
