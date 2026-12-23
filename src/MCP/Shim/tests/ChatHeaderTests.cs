using System.Net;
using System.Text;
using AiDevHelpers.MCP.Shim;
using Xunit;

namespace AiDevHelpers.MCP.Shim.Tests;

public sealed class ChatHeaderTests
{
    private sealed class Capture : HttpMessageHandler
    {
        public HttpRequestMessage? Seen { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
        }
    }

    private sealed class NoToken : ITokenSource
    {
        public Task<string?> AccessTokenAsync(CancellationToken ct) => Task.FromResult<string?>(null);

        public Task<bool> ReauthorizeAsync(string? callerName, CancellationToken ct) => Task.FromResult(false);
    }

    private static async Task<HttpRequestMessage> SendAsync(string? session)
    {
        var capture = new Capture();
        using var http = new HttpClient(capture);
        var relay = new McpRelay(http, new Uri("http://127.0.0.1:1/mcp"), new NoToken(), session, @"F:\wt\é");
        await relay.ForwardAsync("{\"jsonrpc\":\"2.0\",\"method\":\"ping\"}", CancellationToken.None);
        return capture.Seen!;
    }

    [Fact]
    public async Task TheChatAndFolderGoWithEveryRequest()
    {
        var seen = await SendAsync("715174b5-79bd-4433-8788-953a203ae811");

        Assert.Equal("715174b5-79bd-4433-8788-953a203ae811", Assert.Single(seen.Headers.GetValues("X-AiDev-Chat")));
        Assert.Equal(@"F:\wt\é", Encoding.UTF8.GetString(Convert.FromBase64String(Assert.Single(seen.Headers.GetValues("X-AiDev-Folder")))));
    }

    [Fact]
    public async Task WithoutASessionIdNothingIsSent() => Assert.False((await SendAsync(null)).Headers.Contains("X-AiDev-Chat"));
}
