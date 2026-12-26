using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>The cleanup planner: refusals leave a worktree out whole, and accepted steps run submodules first, deepest first.</summary>
public sealed class CleanupPlannerTests
{
    private const string Main = "C:/repo";

    private static WorktreeScan Clean(string path, string branch) =>
        new(path, branch, Detached: false, Locked: false, Dirty: false, MergedIntoWip: true, Submodules: [], TopLevelDirty: false);

    private static CleanupScan Scan(params WorktreeScan[] items) => new(items);

    [Fact]
    public void CleanMergedWorktreeGivesRemovalThenBranchDelete()
    {
        var result = CleanupPlanner.Plan(Scan(Clean("C:/wt/a", "feat/a")), ["C:/wt/a"], "wip", Main);

        Assert.Empty(result.Refusals);
        Assert.Equal(
            [(CleanupKind.RemoveWorktree, "C:/wt/a"), (CleanupKind.DeleteBranch, "feat/a")],
            result.Actions.Select(a => (a.Kind, a.Target)).ToList());
    }

    [Theory]
    [InlineData("uncommitted files in the worktree itself")]
    public void TopLevelDirtyIsRefused(string reason)
    {
        var dirty = Clean("C:/wt/a", "feat/a") with { TopLevelDirty = true, Dirty = true };

        var result = CleanupPlanner.Plan(Scan(dirty), ["C:/wt/a"], "wip", Main);

        Assert.Empty(result.Actions);
        Assert.Contains(result.Refusals, r => r.Reason == reason);
    }

    [Fact]
    public void UnmergedCleanBranchIsMergedBeforeRemoval()
    {
        var unmerged = Clean("C:/wt/a", "feat/a") with { MergedIntoWip = false };

        var result = CleanupPlanner.Plan(Scan(unmerged), ["C:/wt/a"], "wip", Main);

        Assert.Empty(result.Refusals);
        Assert.Equal(
            [(CleanupKind.MergeBranch, "feat/a"), (CleanupKind.RemoveWorktree, "C:/wt/a"), (CleanupKind.DeleteBranch, "feat/a")],
            result.Actions.Select(a => (a.Kind, a.Target)).ToList());
    }

    [Fact]
    public void LockedWorktreeIsRefused()
    {
        var locked = Clean("C:/wt/a", "feat/a") with { Locked = true };

        var result = CleanupPlanner.Plan(Scan(locked), ["C:/wt/a"], "wip", Main);

        Assert.Empty(result.Actions);
        Assert.Contains(result.Refusals, r => r.Reason == "the worktree is locked");
    }

    [Theory]
    [InlineData("wip")]
    [InlineData("main")]
    [InlineData("dev")]
    public void ProtectedBranchIsRefused(string branch)
    {
        var result = CleanupPlanner.Plan(Scan(Clean("C:/wt/a", branch)), ["C:/wt/a"], "wip", Main);

        Assert.Empty(result.Actions);
        Assert.Contains(result.Refusals, r => r.Reason.Contains("protected"));
    }

    [Fact]
    public void MainCheckoutIsRefused()
    {
        var result = CleanupPlanner.Plan(Scan(Clean(Main, "wip")), [Main], "wip", Main);

        Assert.Empty(result.Actions);
        Assert.Contains(result.Refusals, r => r.Reason == "this is the main checkout");
    }

    [Fact]
    public void UnmergedWorktreeWithDirtySubmoduleIsAccepted()
    {
        var published = Clean("C:/wt/a", "feat/a") with
        {
            MergedIntoWip = false,
            Dirty = true,
            Submodules = [new SubmoduleState("external/A", 2, Dirty: true, Branch: "feat/s")],
        };

        var result = CleanupPlanner.Plan(Scan(published), ["C:/wt/a"], "wip", Main);

        Assert.Empty(result.Refusals);
        Assert.Contains(result.Actions, a => a.Kind == CleanupKind.RemoveWorktree);
    }

    [Fact]
    public void SubmodulesPublishDeepestFirstBeforeAnyRemoval()
    {
        var withSubs = Clean("C:/wt/a", "feat/a") with
        {
            Submodules =
            [
                new SubmoduleState("external/A", 2, Dirty: true),
                new SubmoduleState("external/A/inner", 3, Dirty: true),
            ],
        };

        var result = CleanupPlanner.Plan(Scan(withSubs), ["C:/wt/a"], "wip", Main);

        Assert.Equal(
            [
                (CleanupKind.PublishSubmodule, "external/A/inner"),
                (CleanupKind.PublishSubmodule, "external/A"),
                (CleanupKind.RemoveWorktree, "C:/wt/a"),
                (CleanupKind.DeleteBranch, "feat/a"),
            ],
            result.Actions.Select(a => (a.Kind, a.Target)).ToList());
    }
}
