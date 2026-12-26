using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

// The stdio shim relays one JSON-RPC line at a time to the single HTTP MCP server and writes the reply lines back.
public sealed class McpRelayTests
{
    private static readonly Uri Endpoint = new("http://127.0.0.1:5058/mcp");
    private const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}";
    private const string InitializeNamed = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"claude-code\"}}}";
    private const string ListTools = "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/list\"}";
    private const string Notification = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}";

    /// <summary>A handler that answers from a function and records what was sent.</summary>
    private sealed class FakeServer(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Seen { get; } = new();
        public List<string> SeenBodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add(request);
            SeenBodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            return answer(request);
        }
    }

    /// <summary>Hands out a fixed token; a re-authorization swaps in the one it is given.</summary>
    private sealed class FakeTokens(string? token, string? afterReauth = null, bool reauthOk = true) : ITokenSource
    {
        public string? Current { get; private set; } = token;
        public int Reauthorizations { get; private set; }

        public Task<string?> AccessTokenAsync(CancellationToken ct) => Task.FromResult(Current);

        public string? LastCaller { get; private set; }

        public Task<bool> ReauthorizeAsync(string? callerName, CancellationToken ct)
        {
            Reauthorizations++;
            LastCaller = callerName;
            if (reauthOk)
            {
                Current = afterReauth;
            }

            return Task.FromResult(reauthOk);
        }
    }

    private static McpRelay Relay(FakeServer server, ITokenSource? tokens = null) =>
        new(new HttpClient(server), Endpoint, tokens ?? new FakeTokens(null));

    [Fact]
    public async Task ClosingEndsTheSessionSoTheChatStopsCounting()
    {
        var server = new FakeServer(_ =>
        {
            var reply = Json("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}");
            reply.Headers.Add("Mcp-Session-Id", "session-9");
            return reply;
        });
        var relay = Relay(server);

        await relay.EndSessionAsync(CancellationToken.None);
        Assert.Empty(server.Seen);

        await relay.ForwardAsync(Initialize, CancellationToken.None);
        await relay.EndSessionAsync(CancellationToken.None);

        var last = server.Seen[^1];
        Assert.Equal(HttpMethod.Delete, last.Method);
        Assert.Equal("session-9", last.Headers.GetValues("Mcp-Session-Id").Single());
    }

    [Fact]
    public async Task TheBearerTokenIsSent()
    {
        var server = new FakeServer(_ => Json("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}"));

        await Relay(server, new FakeTokens("tok-1")).ForwardAsync(Initialize, CancellationToken.None);

        Assert.Equal("Bearer tok-1", server.Seen.Single().Headers.Authorization?.ToString());
    }

    [Fact]
    public async Task A401ReauthorizesAndRetriesOnceForANamedClient()
    {
        var server = new FakeServer(request => request.Headers.Authorization?.Parameter == "new"
            ? Json("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}")
            : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var tokens = new FakeTokens("old", afterReauth: "new");

        var outputs = await Relay(server, tokens).ForwardAsync(InitializeNamed, CancellationToken.None);

        Assert.Equal(new[] { "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}" }, outputs);
        Assert.Equal(1, tokens.Reauthorizations);
        Assert.Equal("claude-code", tokens.LastCaller);
        Assert.Equal(2, server.Seen.Count);
    }

    [Fact]
    public async Task A401WithoutAClientNameIsRefusedWithoutAnApproval()
    {
        var server = new FakeServer(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var tokens = new FakeTokens("old", afterReauth: "new");

        var outputs = await Relay(server, tokens).ForwardAsync(ListTools, CancellationToken.None);

        Assert.Equal(0, tokens.Reauthorizations);
        Assert.Single(outputs);
        Assert.Contains("no client name yet", outputs[0]);
    }

    [Fact]
    public async Task TheCallingClientsNameFromInitializeIsPassedToTheApproval()
    {
        var server = new FakeServer(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var tokens = new FakeTokens("old", reauthOk: false);
        var named = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"claude-code\",\"version\":\"2\"}}}";

        await Relay(server, tokens).ForwardAsync(named, CancellationToken.None);

        Assert.Equal("claude-code", tokens.LastCaller);
    }

    [Fact]
    public async Task TheOwnerKeyIsSentOnEveryRequestIncludingAfterAReopen()
    {
        var initializes = 0;
        var server = new FakeServer(request =>
        {
            if (request.Headers.TryGetValues("Mcp-Session-Id", out var ids))
            {
                return ids.Single() == "old"
                    ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : Json("{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}");
            }

            initializes++;
            var reply = Json("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}");
            reply.Headers.Add("Mcp-Session-Id", initializes == 1 ? "old" : "new");
            return reply;
        });
        var relay = Relay(server);

        await relay.ForwardAsync(InitializeNamed, CancellationToken.None);
        await relay.ForwardAsync(ListTools, CancellationToken.None);

        var owners = server.Seen.Select(r => r.Headers.TryGetValues("X-Timer-Owner", out var v) ? v.Single() : null).ToList();
        Assert.Equal(4, owners.Count);
        Assert.All(owners, owner => Assert.Matches("^[0-9a-f]{32}$", owner!));
        Assert.Single(owners.Distinct());
    }

    [Fact]
    public async Task WithoutAClientNameNoOwnerKeyIsSent()
    {
        var server = new FakeServer(_ => Json("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}"));

        await Relay(server).ForwardAsync(Initialize, CancellationToken.None);

        Assert.All(server.Seen, r => Assert.False(r.Headers.Contains("X-Timer-Owner")));
    }

    [Fact]
    public async Task AnUnapprovedCallerGetsAnErrorReply()
    {
        var server = new FakeServer(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var tokens = new FakeTokens("old", reauthOk: false);

        var outputs = await Relay(server, tokens).ForwardAsync(ListTools, CancellationToken.None);

        var reply = Assert.Single(outputs);
        using var doc = JsonDocument.Parse(reply);
        Assert.Equal(7, doc.RootElement.GetProperty("id").GetInt32());
        Assert.True(doc.RootElement.TryGetProperty("error", out _));
    }

    [Fact]
    public async Task AForgottenSessionIsReopenedAndTheRequestRetried()
    {
        var restarted = false;
        var server = new FakeServer(request =>
        {
            var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            if (body.Contains("notifications/initialized", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.Accepted);
            }

            if (!request.Headers.Contains("Mcp-Session-Id"))
            {
                var reply = Json("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}");
                reply.Headers.Add("Mcp-Session-Id", restarted ? "new" : "old");
                return reply;
            }

            if (restarted && request.Headers.GetValues("Mcp-Session-Id").Single() == "old")
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return Json("{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}");
        });
        var relay = Relay(server);

        await relay.ForwardAsync(Initialize, CancellationToken.None);
        await relay.ForwardAsync(Notification, CancellationToken.None);
        restarted = true;
        var outputs = await relay.ForwardAsync(ListTools, CancellationToken.None);

        Assert.Equal(new[] { "{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}" }, outputs);
        Assert.Equal("new", relay.SessionId);
        Assert.Equal("new", server.Seen.Last().Headers.GetValues("Mcp-Session-Id").Single());
    }

    [Fact]
    public async Task ProgressNoticesAreEmittedWhileTheCallRuns()
    {
        var pipe = new System.IO.Pipelines.Pipe();
        var server = new FakeServer(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(pipe.Reader.AsStream()) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("text/event-stream");
            return response;
        });
        var progress = "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\",\"params\":{\"progressToken\":\"p\",\"progress\":1}}";
        var result = "{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}";
        var emitted = new List<string>();
        var firstEmitted = new TaskCompletionSource();

        var call = Relay(server).ForwardAsync(ListTools, line =>
        {
            emitted.Add(line);
            firstEmitted.TrySetResult();
            return Task.CompletedTask;
        }, CancellationToken.None);

        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes($"data: {progress}\n\n"));
        await firstEmitted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new[] { progress }, emitted);
        Assert.False(call.IsCompleted);

        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes($"data: {result}\n\n"));
        pipe.Writer.Complete();
        await call;
        Assert.Equal(new[] { progress, result }, emitted);
    }

    /// <summary>An event stream that hands out its text and then fails, as a connection does when the service restarts.</summary>
    private sealed class DroppedStream(string before) : MemoryStream(Encoding.UTF8.GetBytes(before))
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var read = await base.ReadAsync(buffer, ct);
            return read > 0 ? read : throw new IOException("An existing connection was forcibly closed by the remote host.");
        }
    }

    private static HttpResponseMessage Dropped(string before)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new DroppedStream(before)) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("text/event-stream");
        return response;
    }

    [Fact]
    public async Task ADroppedConnectionAnswersTheRequestWithAnErrorAndTheNextRequestWorks()
    {
        var calls = 0;
        var server = new FakeServer(_ => ++calls == 1 ? Dropped("") : Json("{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}"));
        var relay = Relay(server);

        var failed = await relay.ForwardAsync(ListTools, CancellationToken.None);
        var next = await relay.ForwardAsync(ListTools, CancellationToken.None);

        using var doc = JsonDocument.Parse(Assert.Single(failed));
        Assert.Equal(7, doc.RootElement.GetProperty("id").GetInt32());
        Assert.True(doc.RootElement.TryGetProperty("error", out _));
        Assert.Equal(new[] { "{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}" }, next);
    }

    [Fact]
    public async Task ADropAfterTheReplyDoesNotAnswerTheRequestTwice()
    {
        var result = "{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}";
        var server = new FakeServer(_ => Dropped($"data: {result}\n\n"));

        var outputs = await Relay(server).ForwardAsync(ListTools, CancellationToken.None);

        Assert.Equal(new[] { result }, outputs);
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        return response;
    }

    [Fact]
    public async Task AJsonReplyIsForwardedAsOneLine()
    {
        var server = new FakeServer(_ => Json("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}"));

        var outputs = await Relay(server).ForwardAsync(Initialize, CancellationToken.None);

        Assert.Equal(new[] { "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}" }, outputs);
    }

    [Fact]
    public async Task AnEventStreamReplyIsUnwrappedToItsJson()
    {
        var body = "event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{\"tools\":[]}}\n\n";
        var server = new FakeServer(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "text/event-stream"),
        });

        var outputs = await Relay(server).ForwardAsync(ListTools, CancellationToken.None);

        Assert.Equal(new[] { "{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{\"tools\":[]}}" }, outputs);
    }

    [Fact]
    public async Task TheSessionIdFromInitializeIsSentOnLaterRequests()
    {
        var server = new FakeServer(request =>
        {
            var response = Json("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}");
            if (request.Headers.Contains("Mcp-Session-Id"))
            {
                return Json("{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{}}");
            }

            response.Headers.Add("Mcp-Session-Id", "session-abc");
            return response;
        });
        var relay = Relay(server);

        await relay.ForwardAsync(Initialize, CancellationToken.None);
        await relay.ForwardAsync(ListTools, CancellationToken.None);

        Assert.Equal("session-abc", relay.SessionId);
        Assert.Equal("session-abc", server.Seen[1].Headers.GetValues("Mcp-Session-Id").Single());
    }

    [Fact]
    public async Task ANotificationGetsNoOutput()
    {
        var server = new FakeServer(_ => new HttpResponseMessage(HttpStatusCode.Accepted));

        var outputs = await Relay(server).ForwardAsync(Notification, CancellationToken.None);

        Assert.Empty(outputs);
    }

    [Fact]
    public async Task ARequestIsAnsweredWithAnErrorWhenTheServerIsDown()
    {
        var server = new FakeServer(_ => throw new HttpRequestException("connection refused"));

        var outputs = await Relay(server).ForwardAsync(ListTools, CancellationToken.None);

        var reply = Assert.Single(outputs);
        using var doc = JsonDocument.Parse(reply);
        Assert.Equal(7, doc.RootElement.GetProperty("id").GetInt32());
        Assert.True(doc.RootElement.TryGetProperty("error", out _));
    }

    [Fact]
    public async Task ANotificationIsSilentWhenTheServerIsDown()
    {
        var server = new FakeServer(_ => throw new HttpRequestException("connection refused"));

        var outputs = await Relay(server).ForwardAsync(Notification, CancellationToken.None);

        Assert.Empty(outputs);
    }

    [Fact]
    public async Task TheLineIsSentAsIs()
    {
        var server = new FakeServer(_ => Json("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}"));

        await Relay(server).ForwardAsync(Initialize, CancellationToken.None);

        Assert.Equal(Initialize, server.SeenBodies.Single());
        Assert.Contains("application/json", server.Seen.Single().Headers.Accept.ToString());
    }
}
