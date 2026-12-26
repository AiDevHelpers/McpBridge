using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class ApprovalScopeTests
{
    private static readonly string[] Ours = [@"C:\src\app"];
    private static readonly string[] Claude = [@"C:\claude\extra"];

    private static string Args(string path) => "{\"path\":\"" + path.Replace("\\", "\\\\") + "\"}";

    [Fact]
    public void AWriteInsideOurRootRunsWithoutAPrompt()
    {
        Assert.False(ApprovalScope.GateAsks("build", Args(@"C:\src\app\a.cs"), Ours, [], false));
    }

    [Fact]
    public void AWorktreeFolderNextToARepoIsARootWithoutAPrompt()
    {
        var roots = ApprovalScope.WithWorktreeRoots([@"F:\source\McpBridge"]);

        Assert.Contains(@"F:\source\McpBridge-wt", roots);
        Assert.False(ApprovalScope.GateAsks("build", Args(@"F:\source\McpBridge-wt\feat\src\a.cs"), roots, [], false));
    }

    [Fact]
    public void AFolderThatOnlySharesTheWorktreeNamePrefixStillAsks()
    {
        var roots = ApprovalScope.WithWorktreeRoots([@"F:\source\McpBridge"]);

        Assert.True(ApprovalScope.GateAsks("build", Args(@"F:\source\McpBridge-wt2\a.cs"), roots, [], false));
    }

    [Fact]
    public void AWriteOutsideEveryRootAsks()
    {
        Assert.True(ApprovalScope.GateAsks("build", Args(@"C:\Windows\x.txt"), Ours, Claude, true));
    }

    [Fact]
    public void ARootIsNotAPrefixOfAnotherFolder()
    {
        Assert.True(ApprovalScope.GateAsks("build", Args(@"C:\src\app2\a.cs"), Ours, [], false));
    }

    [Fact]
    public void ATraversalOutOfTheRootAsks()
    {
        Assert.True(ApprovalScope.GateAsks("build", Args(@"C:\src\app\..\other\a.cs"), Ours, [], false));
    }

    [Fact]
    public void AClaudeFolderAsksUntilTheAnswerIsYes()
    {
        var args = Args(@"C:\claude\extra\b.txt");
        Assert.True(ApprovalScope.GateAsks("build", args, Ours, Claude, claudeAllowed: false));
        Assert.True(ApprovalScope.NeedsClaudeFolders(args, Ours, Claude));
        Assert.False(ApprovalScope.GateAsks("build", args, Ours, Claude, claudeAllowed: true));
    }

    [Fact]
    public void AScriptInsideOurRootRunsUnlessElevated()
    {
        const string inside = "{\"repoPath\":\"C:\\\\src\\\\app\",\"script\":\"a.ps1\"}";
        const string elevated = "{\"repoPath\":\"C:\\\\src\\\\app\",\"script\":\"a.ps1\",\"elevated\":true}";
        const string outside = "{\"repoPath\":\"C:\\\\other\",\"script\":\"a.ps1\"}";

        Assert.False(ApprovalScope.GateAsks("script_run", inside, Ours, [], false));
        Assert.True(ApprovalScope.GateAsks("script_run", elevated, Ours, [], false));
        Assert.True(ApprovalScope.GateAsks("script_run", outside, Ours, [], false));
    }

    [Fact]
    public void ALowCallWithNoPathRuns()
    {
        Assert.False(ApprovalScope.GateAsks("build", "{\"text\":\"x\"}", Ours, [], false));
    }

    [Fact]
    public void ASafeToolNeverAsksAndAHighOneAlwaysDoes()
    {
        Assert.False(ApprovalScope.GateAsks("plan", Args(@"C:\Windows\x.txt"), Ours, [], false));
        Assert.True(ApprovalScope.GateAsks("tool_install", Args(@"C:\src\app\a.cs"), Ours, [], false));
    }

    [Theory]
    [InlineData("package_restore")]
    [InlineData("package_update_confirm")]
    [InlineData("ide_start_debugging")]
    [InlineData("self_test_run_all")]
    [InlineData("live_test_start")]
    [InlineData("script_run")]
    [InlineData("ide_kill_process")]
    [InlineData("process_kill")]
    public void AToolThatStaysInTheWorktreeIsLow(string tool)
    {
        Assert.Equal(AiDevHelpers.Plugins.DangerLevel.Low, ToolClassification.LevelOf(tool));
    }

    [Fact]
    public void NoRootsMeansEveryCallAsks()
    {
        Assert.True(ApprovalScope.GateAsks("build", Args(@"C:\src\app\a.cs"), [], [], false));
    }

    [Fact]
    public void UnreadableArgumentsFailClosed()
    {
        Assert.True(ApprovalScope.RunsElevated("script_run", "{not json"));
        Assert.False(ApprovalScope.RunsElevated("script_run", "[1]"));
        Assert.Empty(ApprovalScope.PathsIn("{not json"));
        Assert.Empty(ApprovalScope.PathsIn("[1]"));
        Assert.Empty(ApprovalScope.PathsIn(null));
        Assert.False(ApprovalScope.NeedsClaudeFolders(null, Ours, Claude));
    }

    [Fact]
    public void ClaudeSettingsGiveOnlyTheirAdditionalDirectories()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{\"permissions\":{\"additionalDirectories\":[\"C:\\\\claude\\\\extra\",\"\",3]}}");
            Assert.Equal([@"C:\claude\extra"], ApprovalScope.RootsFromClaudeSettings(file));

            File.WriteAllText(file, "not json");
            Assert.Empty(ApprovalScope.RootsFromClaudeSettings(file));
        }
        finally
        {
            File.Delete(file);
        }

        Assert.Empty(ApprovalScope.RootsFromClaudeSettings(file));
    }
}
