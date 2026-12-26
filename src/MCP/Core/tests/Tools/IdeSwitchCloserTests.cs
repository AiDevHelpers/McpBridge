using AiDevHelpers.IdeHelpers.Core;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>A safe switch closes only the Visual Studio solutions under its folder, and reopens them in the same windows.</summary>
public sealed class IdeSwitchCloserTests
{
    private static VsInstance Instance(int pid, string solution, string ide = "VisualStudio") =>
        new(pid, "pipe" + pid, solution, DateTime.UtcNow, ide, Array.Empty<string>());

    [Fact]
    public async Task ClosesAndReopensOnlyTheSolutionsUnderTheFolder()
    {
        var bridge = new FakeIdeBridge();
        bridge.Instances.Add(Instance(1, @"F:\work\app\app.slnx"));
        bridge.Instances.Add(Instance(2, @"F:\work\app-wt\app.slnx"));
        bridge.Instances.Add(Instance(3, @"F:\work\app\app.slnx", "VsCode"));

        var closed = await new IdeSwitchCloser(() => bridge).CloseAsync(@"F:\work\app", CancellationToken.None);
        var reopenError = await closed.Reopen(CancellationToken.None);

        Assert.Null(closed.Error);
        Assert.Null(reopenError);
        Assert.Equal(["closeSolution", "openSolution"], bridge.Calls.Select(c => c.Action));
        Assert.All(bridge.Calls, c => Assert.Equal(1, c.Pid));
        Assert.Contains("\"saveFirst\":true", bridge.Calls[0].Args, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusedCloseIsReported()
    {
        var bridge = new FakeIdeBridge((_, _) => "{\"ok\":false,\"error\":\"busy\"}");
        bridge.Instances.Add(Instance(1, @"F:\work\app\app.slnx"));

        var closed = await new IdeSwitchCloser(() => bridge).CloseAsync(@"F:\work\app", CancellationToken.None);

        Assert.Equal("busy", closed.Error);
    }

    [Fact]
    public async Task AnOpenSolutionTheBridgeCannotSeeIsRefusedNotSkipped()
    {
        var folder = Directory.CreateTempSubdirectory("ideclose").FullName;
        File.WriteAllText(Path.Combine(folder, "IdeTest.slnx"), "");
        var bridge = new FakeIdeBridge();
        var closer = new IdeSwitchCloser(() => bridge, () => ["IdeTest - Microsoft Visual Studio"]);

        var closed = await closer.CloseAsync(folder, CancellationToken.None);

        Assert.Equal(["IdeTest"], closed.Unlisted);
        Assert.Empty(bridge.Calls);
    }

    [Fact]
    public async Task AWindowForAnotherSolutionDoesNotBlockTheSwitch()
    {
        var folder = Directory.CreateTempSubdirectory("ideclose").FullName;
        File.WriteAllText(Path.Combine(folder, "IdeTest.slnx"), "");
        var bridge = new FakeIdeBridge();
        var closer = new IdeSwitchCloser(() => bridge, () => ["AiDevHelpers - Microsoft Visual Studio"]);

        var closed = await closer.CloseAsync(folder, CancellationToken.None);

        Assert.True(closed.Unlisted is null or { Count: 0 });
    }
}
