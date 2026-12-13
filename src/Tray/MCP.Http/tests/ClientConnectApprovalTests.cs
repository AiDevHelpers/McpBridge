using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

public sealed class ClientConnectApprovalTests
{
    private const string Name = "Claude Code";
    private const string Redirect = "http://localhost:3118/callback";
    private const string State = "st123";

    private DateTime _now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private static string DigestFor() => ClientConnectWire.Digest(Name, Redirect, "challenge", State, "http://127.0.0.1:5058/mcp");

    private ClientConnectApprover Approver(IClientConnectChannel? channel, TimeSpan? wait = null) =>
        new(channel, () => _now, wait);

    private Task<bool> Ask(ClientConnectApprover approver, int registered = 0, CancellationToken ct = default) =>
        approver.ApproveAsync(Name, Redirect, DigestFor(), registered, ct);

    /// <summary>Approves every request, echoing its nonce and digest.</summary>
    private sealed class ApprovingChannel : IClientConnectChannel
    {
        public List<ClientConnectRequest> Requests { get; } = new();

        public Task<ClientConnectReply?> RequestAsync(ClientConnectRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult<ClientConnectReply?>(new ClientConnectReply(request.Nonce, request.Digest, true));
        }
    }

    /// <summary>Never answers; the call waits until its token is cancelled.</summary>
    private sealed class BlockingChannel : IClientConnectChannel
    {
        public int Calls { get; private set; }

        public async Task<ClientConnectReply?> RequestAsync(ClientConnectRequest request, CancellationToken ct)
        {
            Calls++;
            await Task.Delay(Timeout.Infinite, ct);
            return null;
        }
    }

    [Fact]
    public async Task DenyWhenTrayMissing()
    {
        Assert.False(await Ask(Approver(null)));

        // No tray, so no pipe: the real channel fails to connect and the request is refused.
        var pipe = ApprovalWire.PipeNamePrefix + "test.cc." + Guid.NewGuid().ToString("N");
        var approver = Approver(new NamedPipeClientConnectChannel(pipe), TimeSpan.FromMilliseconds(300));
        Assert.False(await Ask(approver));
    }

    [Fact]
    public async Task DenyOnTimeout()
    {
        var approver = Approver(new BlockingChannel(), TimeSpan.FromMilliseconds(50));

        Assert.False(await Ask(approver));
    }

    [Fact]
    public async Task AllowIssuesCode()
    {
        var channel = new ApprovingChannel();

        Assert.True(await Ask(Approver(channel)));
        Assert.Single(channel.Requests);
        Assert.Equal(Name, channel.Requests[0].ClientName);
        Assert.Equal(Redirect, channel.Requests[0].RedirectUri);
    }

    [Fact]
    public void DenyRedirectsWithError()
    {
        var uri = OAuthRedirects.Denied(Redirect, State);

        Assert.StartsWith(Redirect + "?", uri);
        Assert.Contains("error=access_denied", uri);
        Assert.Contains("state=" + State, uri);
    }

    [Fact]
    public async Task NonceMustMatch()
    {
        var channel = new FixedReplyChannel(new ClientConnectReply("other-nonce", DigestFor(), true));

        Assert.False(await Ask(Approver(channel)));
    }

    [Fact]
    public async Task DigestMustMatch()
    {
        var channel = new FixedReplyChannel(null, replyDigest: "tampered");

        Assert.False(await Ask(Approver(channel)));
    }

    [Fact]
    public async Task ReplayedApprovalRejected()
    {
        var channel = new ApprovingChannel();
        var approver = Approver(channel);
        Assert.True(await Ask(approver));

        // The same reply comes back for a new request: its nonce is not the new request's, so it is refused.
        var previous = channel.Requests[0];
        var replay = new FixedReplyChannel(new ClientConnectReply(previous.Nonce, previous.Digest, true));
        Assert.False(await Ask(Approver(replay)));
    }

    [Fact]
    public async Task PendingExpiresAfter30s()
    {
        var channel = new ClockAdvancingChannel(() => _now = _now.AddSeconds(31));

        Assert.False(await Ask(Approver(channel)));
    }

    [Fact]
    public async Task CapsEnforced()
    {
        // The sixth pending request is refused at once, while five wait for the one prompt.
        var blocking = new BlockingChannel();
        var approver = Approver(blocking);
        using var cts = new CancellationTokenSource();
        var waiting = Enumerable.Range(0, ClientConnectApprover.MaxPendingApprovals)
            .Select(_ => Ask(approver, 0, cts.Token)).ToList();
        await WaitUntil(() => approver.PendingCount == ClientConnectApprover.MaxPendingApprovals);

        Assert.False(await Ask(approver));

        cts.Cancel();
        foreach (var task in waiting)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        }

        // At the registered-client cap, no prompt is shown at all.
        var channel = new ApprovingChannel();
        Assert.False(await Ask(Approver(channel), ClientConnectApprover.MaxRegisteredClients));
        Assert.Empty(channel.Requests);
    }

    [Fact]
    public void UnknownKindDenied()
    {
        var reply = ClientConnectWire.Encode(new ClientConnectReply("n", "d", true)).Replace("client-connect-reply", "bogus");
        var request = ClientConnectWire.Encode(new ClientConnectRequest("n", Name, Redirect, "d", _now, _now.AddSeconds(30)))
            .Replace("\"client-connect\"", "\"bogus\"");

        Assert.Null(ClientConnectWire.DecodeReply(reply));
        Assert.Null(ClientConnectWire.DecodeRequest(request));
    }

    [Fact]
    public void OtherWireVersionDenied()
    {
        var line = ClientConnectWire.Encode(new ClientConnectReply("n", "d", true)).Replace("\"v\":2", "\"v\":1");

        Assert.Null(ClientConnectWire.DecodeReply(line));
    }

    [Fact]
    public void RequestRoundTrips()
    {
        var sent = new ClientConnectRequest("nonce1", Name, Redirect, "digest1", _now, _now.AddSeconds(30));

        var got = ClientConnectWire.DecodeRequest(ClientConnectWire.Encode(sent));

        Assert.NotNull(got);
        Assert.Equal(sent.Nonce, got!.Nonce);
        Assert.Equal(sent.ClientName, got.ClientName);
        Assert.Equal(sent.RedirectUri, got.RedirectUri);
        Assert.Equal(sent.Digest, got.Digest);
        Assert.Equal(sent.ExpiresUtc, got.ExpiresUtc);
    }

    private sealed class FixedReplyChannel(ClientConnectReply? reply, string? replyDigest = null) : IClientConnectChannel
    {
        public Task<ClientConnectReply?> RequestAsync(ClientConnectRequest request, CancellationToken ct) =>
            Task.FromResult<ClientConnectReply?>(reply ?? new ClientConnectReply(request.Nonce, replyDigest ?? request.Digest, true));
    }

    private sealed class ClockAdvancingChannel(Action advance) : IClientConnectChannel
    {
        public Task<ClientConnectReply?> RequestAsync(ClientConnectRequest request, CancellationToken ct)
        {
            advance();
            return Task.FromResult<ClientConnectReply?>(new ClientConnectReply(request.Nonce, request.Digest, true));
        }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}
