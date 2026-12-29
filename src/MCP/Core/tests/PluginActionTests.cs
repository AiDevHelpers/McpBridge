using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Plugins;
using AiDevHelpers.Plugins.Settings;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

public sealed class PluginActionTests : IDisposable
{
    private readonly string audit = Path.Combine(Path.GetTempPath(), "actions-" + Guid.NewGuid().ToString("N") + ".log");
    private readonly Handler handler = new();
    private readonly Channel channel = new();

    public void Dispose() => File.Delete(audit);

    private PluginActions Actions(ToolMode? mode, bool dev = false)
    {
        var actions = new PluginActions(_ => mode, () => false, audit);
        var declared = new[]
        {
            new SettingAction("go", SettingActionKind.Invoke, "Go", "Goes."),
            new SettingAction("wipe", SettingActionKind.Invoke, "Wipe", "Wipes.") { Danger = DangerLevel.High },
        };
        actions.Add(new PluginActionTarget("acme.x", declared, handler, new PluginCallGuard("acme.x", TimeSpan.FromSeconds(1), 100, 1, () => { }), dev));
        return actions;
    }

    [Theory]
    [InlineData(ToolMode.Allow)]
    [InlineData(ToolMode.Request)]
    public async Task TheClickIsTheApprovalForAnOrdinaryAction(ToolMode mode)
    {
        var result = await Actions(mode).RunAsync("acme.x", "go", null, channel, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(["go"], handler.Ran);
        Assert.Equal(0, channel.Asked);
        Assert.Contains("outcome=ok", File.ReadAllText(audit));
    }

    [Theory]
    [InlineData(ToolMode.Deny, "go")]
    [InlineData(null, "go")]
    [InlineData(ToolMode.Allow, "missing")]
    public async Task ADeniedPluginOrUnknownActionNeverRunsAndIsRecorded(ToolMode? mode, string action)
    {
        var result = await Actions(mode).RunAsync("acme.x", action, null, channel, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Empty(handler.Ran);
        Assert.Contains("action=\"" + action + "\"", File.ReadAllText(audit));
    }

    [Theory]
    [InlineData("wipe", false)]
    [InlineData("go", true)]
    public async Task AHighActionAndADevPluginAskFirstAndANoStopsThem(string action, bool dev)
    {
        var actions = Actions(ToolMode.Allow, dev);

        Assert.False((await actions.RunAsync("acme.x", action, null, channel, CancellationToken.None)).Success);
        Assert.Empty(handler.Ran);

        channel.Answer = true;

        Assert.True((await actions.RunAsync("acme.x", action, null, channel, CancellationToken.None)).Success);
        Assert.Equal(2, channel.Asked);
    }

    [Fact]
    public async Task AThrowingHandlerIsAFailureAndTheThirdOneBlocksThePlugin()
    {
        var actions = Actions(ToolMode.Allow);
        handler.Throw = true;
        for (var i = 0; i < 3; i++)
        {
            Assert.False((await actions.RunAsync("acme.x", "go", null, channel, CancellationToken.None)).Success);
        }

        handler.Throw = false;

        Assert.False((await actions.RunAsync("acme.x", "go", null, channel, CancellationToken.None)).Success);
        Assert.Empty(handler.Ran);
    }

    [Fact]
    public async Task AHandlerThatNeverEndsTimesOut()
    {
        handler.Hang = true;

        var result = await Actions(ToolMode.Allow).RunAsync("acme.x", "go", null, channel, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("outcome=PluginTimedOut", File.ReadAllText(audit));
    }

    [Fact]
    public void TheWireKeepsAResultAndRefusesAnotherShape()
    {
        var request = PluginActionWire.DecodeRequest(PluginActionWire.EncodeRequest("acme.x", "go", null));

        Assert.Equal(("acme.x", "go", (string?)null), request);
        Assert.Equal(new ActionResult(true, "done", true), PluginActionWire.DecodeReply(PluginActionWire.EncodeReply(new ActionResult(true, "done", true))));
        Assert.Null(PluginActionWire.DecodeRequest("""{"v":2,"kind":"plugin-action"}"""));
        Assert.Null(PluginActionWire.DecodeRequest("nonsense"));
    }

    private sealed class Handler : ISettingActionHandler
    {
        public List<string> Ran { get; } = [];

        public bool Throw { get; set; }

        public bool Hang { get; set; }

        public async Task<ActionResult> InvokeAsync(string actionId, CancellationToken cancellationToken)
        {
            if (Throw)
            {
                throw new InvalidOperationException("broken");
            }

            if (Hang)
            {
                await Task.Delay(Timeout.Infinite, CancellationToken.None);
            }

            Ran.Add(actionId);
            return new ActionResult(true, "done");
        }
    }

    private sealed class Channel : IApprovalChannel
    {
        public int Asked { get; private set; }

        public bool Answer { get; set; }

        public Task<ApprovalReply?> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            Asked++;
            return Task.FromResult<ApprovalReply?>(new ApprovalReply(request.Nonce, request.ArgumentsHash, Answer));
        }
    }
}
