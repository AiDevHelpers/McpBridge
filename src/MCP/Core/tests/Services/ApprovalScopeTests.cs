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
        Assert.False(ApprovalScope.NeedsPrompt("file_edit", Args(@"C:\src\app\a.cs"), Ours, [], false));
    }

    [Fact]
    public void AWorktreeFolderNextToARepoIsARootWithoutAPrompt()
    {
        var roots = ApprovalScope.WithWorktreeRoots([@"F:\source\McpBridge"]);

        Assert.Contains(@"F:\source\McpBridge-wt", roots);
        Assert.False(ApprovalScope.NeedsPrompt("file_edit", Args(@"F:\source\McpBridge-wt\feat\src\a.cs"), roots, [], false));
    }

    [Fact]
    public void AFolderThatOnlySharesTheWorktreeNamePrefixStillAsks()
    {
        var roots = ApprovalScope.WithWorktreeRoots([@"F:\source\McpBridge"]);

        Assert.True(ApprovalScope.NeedsPrompt("file_edit", Args(@"F:\source\McpBridge-wt2\a.cs"), roots, [], false));
    }

    [Fact]
    public void AWriteOutsideEveryRootAsks()
    {
        Assert.True(ApprovalScope.NeedsPrompt("file_edit", Args(@"C:\Windows\x.txt"), Ours, Claude, true));
    }

    [Fact]
    public void ARootIsNotAPrefixOfAnotherFolder()
    {
        Assert.True(ApprovalScope.NeedsPrompt("file_edit", Args(@"C:\src\app2\a.cs"), Ours, [], false));
    }

    [Fact]
    public void ATraversalOutOfTheRootAsks()
    {
        Assert.True(ApprovalScope.NeedsPrompt("file_edit", Args(@"C:\src\app\..\other\a.cs"), Ours, [], false));
    }

    [Fact]
    public void AClaudeFolderAsksUntilTheAnswerIsYes()
    {
        var args = Args(@"C:\claude\extra\b.txt");
        Assert.True(ApprovalScope.NeedsPrompt("file_edit", args, Ours, Claude, claudeAllowed: false));
        Assert.True(ApprovalScope.NeedsClaudeFolders(args, Ours, Claude));
        Assert.False(ApprovalScope.NeedsPrompt("file_edit", args, Ours, Claude, claudeAllowed: true));
    }

    [Fact]
    public void ACodeExecutionAlwaysAsks()
    {
        Assert.True(ApprovalScope.NeedsPrompt("script_run", Args(@"C:\src\app\a.ps1"), Ours, [], false));
    }

    [Fact]
    public void ACallWithNoCheckablePathAsks()
    {
        Assert.True(ApprovalScope.NeedsPrompt("file_edit", "{\"text\":\"x\"}", Ours, [], false));
    }

    [Fact]
    public void NoRootsMeansEveryCallAsks()
    {
        Assert.True(ApprovalScope.NeedsPrompt("file_edit", Args(@"C:\src\app\a.cs"), [], [], false));
    }
}
