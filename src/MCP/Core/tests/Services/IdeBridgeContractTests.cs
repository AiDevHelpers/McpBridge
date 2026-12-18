using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

/// <summary>The bridge contract: raw router JSON passes through, and the typed reply is built on top of it without losing the verdict.</summary>
public sealed class IdeBridgeContractTests
{
    [Fact]
    public void FromJson_Success_CarriesResultPidAndIde()
    {
        BridgeReply reply = BridgeReply.FromJson("{\"ok\":true,\"result\":{\"a\":1},\"instance_pid\":77,\"ide\":\"VsCode\"}");

        Assert.True(reply.Ok);
        Assert.Equal(1, reply.Result!.Value.GetProperty("a").GetInt32());
        Assert.Equal(77, reply.Pid);
        Assert.Equal("VsCode", reply.Ide);
        Assert.Null(reply.Error);
    }

    [Fact]
    public void FromJson_Failure_CarriesTheError()
    {
        BridgeReply reply = BridgeReply.FromJson("{\"ok\":false,\"error\":\"No VsCode instance is running.\"}");

        Assert.False(reply.Ok);
        Assert.Equal("No VsCode instance is running.", reply.Error);
        Assert.Null(reply.Result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("<html>502</html>")]
    public void FromJson_EmptyOrNotJson_IsAFailureNotAnException(string text)
    {
        BridgeReply reply = BridgeReply.FromJson(text);

        Assert.False(reply.Ok);
        Assert.False(string.IsNullOrWhiteSpace(reply.Error));
    }

    [Fact(Timeout = 60000)]
    public async Task CallAsync_RoutesThroughCallRawAsyncWithTheIde()
    {
        FakeIdeBridge fake = new((_, _) => "{\"ok\":true,\"instance_pid\":9}");
        IIdeBridge bridge = fake;

        BridgeReply reply = await bridge.CallAsync("VsCode", "startDebugging", new { configuration = "x" }, CancellationToken.None);

        Assert.True(reply.Ok);
        Assert.Equal(9, reply.Pid);
        FakeBridgeCall call = Assert.Single(fake.Calls);
        Assert.Equal(("VsCode", "startDebugging", null, null), (call.Ide, call.Action, call.SolutionPath, call.Pid));
        Assert.Contains("\"configuration\":\"x\"", call.Args, StringComparison.Ordinal);
    }

    [Fact(Timeout = 60000)]
    public async Task CallRawAsync_ReturnsTheRouterJsonUnchanged()
    {
        const string routerJson = "{\"ok\":false,\"busy\":true,\"hint\":\"wait\",\"instances\":[{\"pid\":1}]}";
        FakeIdeBridge bridge = new((_, _) => routerJson);

        string raw = await bridge.CallRawAsync("health", new { }, "C:\\s.sln", CancellationToken.None);

        Assert.Equal(routerJson, raw);
    }
}
