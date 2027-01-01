using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>The dogfood gaps for git_plan: ffOnly merge, force worktree removal, existing-branch worktree, list delete, pushRef form.</summary>
public sealed class DogfoodGapTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dogfood-gap-" + Guid.NewGuid().ToString("N"));

    public DogfoodGapTests() => Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Answers merge-base ancestry from a fixed set, and ref lookups for the branches it names; every other call succeeds with one line.</summary>
    private sealed class Runner(IEnumerable<string>? merged = null, IEnumerable<string>? localBranches = null, IEnumerable<string>? worktrees = null) : IGitRunner
    {
        private readonly HashSet<string> _merged = [.. merged ?? []];
        private readonly HashSet<string> _branches = [.. localBranches ?? []];
        private readonly List<string> Worktrees = [.. worktrees ?? []];
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add(string.Join(' ', arguments));
            if (arguments is ["merge-base", "--is-ancestor", var ancestor, _])
            {
                var ok = _merged.Contains(ancestor);
                return Task.FromResult(new GitResult(ok, ok ? 0 : 1, string.Empty));
            }

            if (arguments is ["worktree", "list", "--porcelain"])
            {
                // The first entry is the main worktree, the repo itself.
                var listed = "worktree " + Path.GetFullPath(workingDirectory) + "\n"
                    + string.Concat(Worktrees.Select(w => "worktree " + Path.GetFullPath(Path.Combine(workingDirectory, w)) + "\n"));
                return Task.FromResult(new GitResult(true, 0, listed));
            }

            if (arguments is ["rev-parse", "--verify", "-q", var ref_] && ref_.StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                var exists = _branches.Contains(ref_["refs/heads/".Length..]);
                return Task.FromResult(new GitResult(exists, exists ? 0 : 1, exists ? "aaa\n" : string.Empty));
            }

            return Task.FromResult(new GitResult(true, 0, arguments[0] == "status" ? string.Empty : "aaa\n"));
        }
    }

    [Fact]
    public async Task FfOnlyMergeIsPlannedWithFastForwardOnly()
    {
        var service = new SourceControlService(new Runner());

        var pending = await service.PlanAsync(_root, "merge", branch: "feat/x", ffOnly: true);

        Assert.Equal(["merge", "--ff-only", "feat/x"], pending.Arguments);
        Assert.Equal("git merge --ff-only feat/x", pending.Description);
    }

    [Fact]
    public async Task FfOnlyIsRefusedForActionsOtherThanMerge()
    {
        var service = new SourceControlService(new Runner());

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_root, "push", branch: "feat/x", ffOnly: true));
    }

    [Fact]
    public async Task ForcedWorktreeRemovalIsPlannedAsHigh()
    {
        var service = new SourceControlService(new Runner(worktrees: ["wt-one"]));

        var pending = await service.PlanAsync(_root, "worktree_remove", path: "wt-one", force: true);

        Assert.Equal(["worktree", "remove", "--force", "wt-one"], pending.Arguments);
        Assert.True(pending.RequiresHigh);
    }

    [Fact]
    public async Task ForceIsRefusedForActionsOtherThanWorktreeRemove()
    {
        var service = new SourceControlService(new Runner());

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_root, "merge", branch: "feat/x", force: true));
    }

    [Fact]
    public async Task WorktreeAddOfAnExistingBranchAttachesItWithoutCreatingIt()
    {
        var service = new SourceControlService(new Runner(localBranches: ["feat/x"]));

        var pending = await service.PlanAsync(_root, "worktree_add", branch: "feat/x", path: "wt-x");

        Assert.Equal(["worktree", "add", "--no-track", "wt-x", "feat/x"], pending.Arguments);
        Assert.DoesNotContain("-b", pending.Arguments);
    }

    [Fact]
    public async Task WorktreeAddOfANewBranchStillCreatesIt()
    {
        var service = new SourceControlService(new Runner());

        var pending = await service.PlanAsync(_root, "worktree_add", branch: "feat/new", path: "wt-new", from: "wip");

        Assert.Equal(["worktree", "add", "--no-track", "-b", "feat/new", "wt-new", "wip"], pending.Arguments);
    }

    [Fact]
    public async Task ABatchLocalDeleteIsOneSequenceOfDeleteSteps()
    {
        var service = new SourceControlService(new Runner(merged: ["a", "b"]));

        var sequence = await service.PlanLocalDeletesAsync(_root, ["a", "b"], "wip");

        Assert.Equal(2, sequence.Steps.Count);
        Assert.All(sequence.Steps, s => Assert.Equal("delete_branch", s.Action));
        Assert.Equal(["a", "b"], sequence.Steps.Select(s => s.Branch));
        Assert.True(service.IsDestructive(sequence.Token));
    }

    [Fact]
    public async Task ABatchLocalDeleteRefusesWhenOneBranchIsNotMerged()
    {
        var service = new SourceControlService(new Runner(merged: ["a"]));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanLocalDeletesAsync(_root, ["a", "b"], "wip"));
    }

    [Fact]
    public async Task ABatchLocalDeleteNeedsBranchesAndMergedInto()
    {
        var service = new SourceControlService(new Runner());

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanLocalDeletesAsync(_root, [], "wip"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanLocalDeletesAsync(_root, ["a"], null));
    }

    [Fact]
    public async Task APushRefWithTheRefsHeadsPrefixIsNotDoubled()
    {
        var service = new SourceControlService(new Runner());

        var pending = await service.PlanAsync(_root, "push", pushRef: "9675a1b:refs/heads/fix/x");

        Assert.Equal(["push", "origin", "9675a1b:refs/heads/fix/x"], pending.Arguments);
    }
}
