using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>The submodule publish chain: commit, merge into wip, push wip, then the parent pointer. Order and refusals.</summary>
public sealed class SubmodulePublishPlannerTests
{
    [Fact]
    public void WorkBranchIsMergedIntoWipBeforeWipIsPushedAndThePointerCommitted()
    {
        var steps = SubmodulePublishPlanner.Plan("S:/sub", "S:/super", "feat/x", "external/sub", "Finish sub work");

        Assert.Equal(
            [
                "S:/sub|add -A",
                "S:/sub|commit -m Finish sub work",
                "S:/sub|switch wip",
                "S:/sub|merge --no-ff --no-edit feat/x",
                "S:/sub|push origin wip",
                "S:/super|add external/sub",
                "S:/super|commit -m Bump external/sub to its pushed wip",
            ],
            steps.Select(s => s.Folder + "|" + string.Join(' ', s.Arguments)).ToList());
    }

    [Fact]
    public void WipAsWorkBranchSkipsTheMerge()
    {
        var steps = SubmodulePublishPlanner.Plan("S:/sub", "S:/super", "wip", "external/sub", "m");

        Assert.DoesNotContain(steps, s => s.Arguments.Contains("merge"));
        Assert.Equal(["push", "origin", "wip"], steps[^3].Arguments);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("dev")]
    public void MainAndDevAreRefused(string branch)
    {
        Assert.Throws<ArgumentException>(() => SubmodulePublishPlanner.Plan("S:/sub", "S:/super", branch, "external/sub", "m"));
    }
}
