using System.IO.Pipes;
using System.Text;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

// A client-connect request goes over the same pipe as a tool approval. The tray answers it with its own decision, echoing the nonce and
// digest; a line it cannot read gets no reply, which the MCP side reads as a refusal.
public sealed class ClientConnectPipeTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private static string UniquePipe() => ApprovalWire.PipeNamePrefix + "test.cc." + Guid.NewGuid().ToString("N");

    private static ClientConnectRequest Request() =>
        new("nonce-1", "Claude Code", "http://localhost:3118/callback", "digest-1", Now, Now.AddSeconds(30));

    /// <summary>Writes one line to the tray's pipe and returns the one line it answers with, or null when it answers nothing.</summary>
    private static async Task<string?> SendAsync(string pipe, string line)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(cts.Token);
        try
        {
            using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, false, 1024, leaveOpen: true);
            await writer.WriteLineAsync(line);
            return await reader.ReadLineAsync(cts.Token);
        }
        catch (IOException)
        {
            // The server closed the pipe on the request (refused without a reply), possibly before the write lands.
            return null;
        }
    }

    [Fact]
    public async Task AYesToAConnectRequestIsEchoed()
    {
        var pipe = UniquePipe();
        using var host = new CancellationTokenSource();
        var serving = ApprovalPipeHost.RunAsync(pipe, _ => Task.FromResult(false), host.Token,
            decideConnect: _ => Task.FromResult(new ClientConnectDecision(true)));

        var line = await SendAsync(pipe, ClientConnectWire.Encode(Request()));
        var reply = line is null ? null : ClientConnectWire.DecodeReply(line);

        Assert.NotNull(reply);
        Assert.True(reply!.Approved);
        Assert.Equal("nonce-1", reply.Nonce);
        Assert.Equal("digest-1", reply.Digest);

        host.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
    }

    [Fact]
    public async Task ANoToAConnectRequestIsRefused()
    {
        var pipe = UniquePipe();
        using var host = new CancellationTokenSource();
        var serving = ApprovalPipeHost.RunAsync(pipe, _ => Task.FromResult(true), host.Token,
            decideConnect: _ => Task.FromResult(new ClientConnectDecision(false)));

        var line = await SendAsync(pipe, ClientConnectWire.Encode(Request()));
        var reply = line is null ? null : ClientConnectWire.DecodeReply(line);

        Assert.NotNull(reply);
        Assert.False(reply!.Approved);

        host.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
    }

    [Fact]
    public async Task AnUnknownKindGetsNoReply()
    {
        var pipe = UniquePipe();
        using var host = new CancellationTokenSource();
        var serving = ApprovalPipeHost.RunAsync(pipe, _ => Task.FromResult(true), host.Token,
            decideConnect: _ => Task.FromResult(new ClientConnectDecision(true)));

        var line = await SendAsync(pipe, "{\"v\":2,\"kind\":\"bogus\",\"nonce\":\"n\"}");

        Assert.Null(line);

        host.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
    }

    [Fact]
    public async Task AlwaysAllowIsEchoedToTheServer()
    {
        var pipe = UniquePipe();
        using var host = new CancellationTokenSource();
        var serving = ApprovalPipeHost.RunAsync(pipe, _ => Task.FromResult(false), host.Token,
            decideConnect: _ => Task.FromResult(new ClientConnectDecision(true, AlwaysAllow: true)));

        var line = await SendAsync(pipe, ClientConnectWire.Encode(Request()));
        var reply = line is null ? null : ClientConnectWire.DecodeReply(line);

        Assert.NotNull(reply);
        Assert.True(reply!.Approved);
        Assert.True(reply.AlwaysAllow);

        host.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serving);
    }

    [Fact]
    public void ThePromptShowsTheRedirectHostAndPortAndFlagsTheName()
    {
        var prompt = ClientConnectPrompt.From(Request());

        Assert.Equal("localhost:3118", prompt.RedirectHostPort);
        Assert.Equal("Claude Code", prompt.ClientName);
        Assert.True(prompt.NameUnverified);
    }
}
