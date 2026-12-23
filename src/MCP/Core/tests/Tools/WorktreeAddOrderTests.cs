using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>The second-worktree hold runs only once a worktree_add has the arguments it needs, so the argument error is what the person sees.</summary>
public sealed class WorktreeAddOrderTests
{
    [Fact]
    public void APathWithNoBranchAndNoFromIsNotComplete()
    {
        Assert.False(SourceControlTools.WorktreeAddHasEnoughArguments("F:/wt/x", branch: null, from: null));
    }

    [Fact]
    public void ABranchAndAFromWithNoPathIsNotComplete()
    {
        Assert.False(SourceControlTools.WorktreeAddHasEnoughArguments(path: null, branch: "feat/x", from: "main"));
    }

    [Fact]
    public void APathAndABranchIsComplete()
    {
        Assert.True(SourceControlTools.WorktreeAddHasEnoughArguments("F:/wt/x", branch: "feat/x", from: null));
    }

    [Fact]
    public void APathAndAFromIsComplete()
    {
        Assert.True(SourceControlTools.WorktreeAddHasEnoughArguments("F:/wt/x", branch: null, from: "main"));
    }
}
