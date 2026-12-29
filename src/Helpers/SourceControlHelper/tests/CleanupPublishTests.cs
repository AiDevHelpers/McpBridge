using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>Publish inside a cleanup token: a top-level dirty submodule is published before its worktree is removed; nested and detached ones are refused.</summary>
public sealed class CleanupPublishTests
{
    private sealed class Git(Dictionary<string, GitResult> answers) : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            var key = workingDirectory + "|" + string.Join(' ', arguments);
            return Task.FromResult(answers.TryGetValue(key, out var result) ? result : new GitResult(true, 0, string.Empty));
        }
    }

    private const string Repo = "C:/repo";
    private const string Wt = "C:/repo-wt/feature";

    private static Dictionary<string, GitResult> Base(string submoduleStatus, string subBranch = "feat/s") => new()
    {
        [Repo + "|worktree list --porcelain"] = new(true, 0, $"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature\n\n"),
        [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, " m external/A\n"),
        [Wt + "|status --porcelain --ignore-submodules=all"] = new(true, 0, string.Empty),
        [Repo + "|merge-base --is-ancestor feature wip"] = new(false, 1, string.Empty),
        [Wt + "|submodule status --recursive"] = new(true, 0, submoduleStatus),
        [Path.Combine(Wt, "external/A") + "|status --porcelain"] = new(true, 0, " M file\n"),
        [Path.Combine(Wt, "external/A") + "|rev-parse --abbrev-ref HEAD"] = new(true, 0, subBranch + "\n"),
    };

    [Fact]
    public async Task TopLevelDirtySubmoduleIsPublishedThenMergedThenRemoved()
    {
        var service = new SourceControlService(new Git(Base(" 1111 external/A (heads/feat/s)\n")));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.NotNull(outcome.Sequence);
        Assert.Equal(
            ["stage", "commit", "switch", "merge", "push", "stage", "commit", "switch", "merge", "worktree_remove", "delete_branch"],
            outcome.Sequence!.Steps.Select(s => s.Action).ToList());
        Assert.Empty(outcome.Refusals);
    }

    [Fact]
    public async Task NestedDirtySubmoduleIsRefused()
    {
        var answers = Base(" 1111 external/A (heads/wip)\n 2222 external/A/inner (heads/wip)\n");
        answers[Path.Combine(Wt, "external/A") + "|status --porcelain"] = new(true, 0, string.Empty);
        answers[Path.Combine(Wt, "external/A/inner") + "|status --porcelain"] = new(true, 0, " M file\n");
        answers[Path.Combine(Wt, "external/A/inner") + "|rev-parse --abbrev-ref HEAD"] = new(true, 0, "feat/s\n");
        var service = new SourceControlService(new Git(answers));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.Null(outcome.Sequence);
        Assert.Contains(outcome.Refusals, r => r.Reason.Contains("nested"));
    }

    [Fact]
    public async Task DetachedDirtySubmoduleIsRefused()
    {
        var service = new SourceControlService(new Git(Base(" 1111 external/A (heads/wip)\n", subBranch: "HEAD")));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.Null(outcome.Sequence);
        Assert.Contains(outcome.Refusals, r => r.Reason.Contains("detached"));
    }

    [Theory]
    [InlineData("D  README.md\nD  src/a.cs\n", "", "")]
    [InlineData(" D README.md\n D src/a.cs\n", "README.md\nsrc/a.cs\n", "README.md\nsrc/a.cs\n")]
    public async Task SubmoduleWithNoCheckedOutFilesIsRefused(string status, string tracked, string deleted)
    {
        // Publishing it would commit the deletion of every file and push that to wip.
        var answers = Base(" 1111 external/A (heads/wip)\n", subBranch: "wip");
        var sub = Path.Combine(Wt, "external/A");
        answers[sub + "|status --porcelain"] = new(true, 0, status);
        answers[sub + "|ls-files"] = new(true, 0, tracked);
        answers[sub + "|ls-files --deleted"] = new(true, 0, deleted);
        var service = new SourceControlService(new Git(answers));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.Null(outcome.Sequence);
        Assert.Contains(outcome.Refusals, r => r.Reason.Contains("checked out"));
    }

    [Fact]
    public async Task SubmoduleThatDeletesOnlySomeFilesIsStillPublished()
    {
        var answers = Base(" 1111 external/A (heads/feat/s)\n");
        var sub = Path.Combine(Wt, "external/A");
        answers[sub + "|status --porcelain"] = new(true, 0, "D  old.cs\n");
        answers[sub + "|ls-files"] = new(true, 0, "README.md\n");
        var service = new SourceControlService(new Git(answers));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.NotNull(outcome.Sequence);
        Assert.Empty(outcome.Refusals);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task NestedPointerIsPublishedOnlyWhenItMovesForward(bool forward, bool published)
    {
        // Publishing the parent commits whatever the nested submodule has checked out, and pushes it to wip.
        var answers = Base(" 1111 external/A (heads/wip)\n+2222 external/A/inner (heads/wip)\n", subBranch: "wip");
        var sub = Path.Combine(Wt, "external/A");
        var inner = Path.Combine(Wt, "external/A/inner");
        answers[sub + "|status --porcelain"] = new(true, 0, " M inner\n");
        answers[sub + "|rev-parse HEAD:inner"] = new(true, 0, "recorded\n");
        answers[inner + "|rev-parse HEAD"] = new(true, 0, "checkedout\n");
        answers[inner + "|merge-base --is-ancestor recorded checkedout"] = new(forward, forward ? 0 : 1, string.Empty);
        var service = new SourceControlService(new Git(answers));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.Equal(published, outcome.Sequence is not null);
        Assert.Equal(!published, outcome.Refusals.Any(r => r.Reason.Contains("backwards")));
    }

    [Fact]
    public async Task CleanupRemovalPlansNoPointerSyncBecausePublishRecordsThePointers()
    {
        // The publish chain commits the new pointer in the worktree before its removal, so nothing is left moved for confirm to record.
        var service = new SourceControlService(new Git(Base(" 1111 external/A (heads/feat/s)\n")));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        var remove = outcome.Sequence!.Steps.Single(s => s.Action == "worktree_remove");
        Assert.Empty(remove.PointerSync);
    }

    [Fact]
    public async Task CleanupTokenNeverDeletesARemoteBranch()
    {
        // Remote deletes stay in PlanRemoteDeletesAsync with their own approval. The cleanup token pushes wip only.
        var service = new SourceControlService(new Git(Base(" 1111 external/A (heads/feat/s)\n")));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.NotNull(outcome.Sequence);
        var steps = outcome.Sequence!.Steps;
        Assert.DoesNotContain(steps, s => s.Action == "delete_remote_branches");
        Assert.DoesNotContain(steps, s => s.Arguments.Any(a => a.StartsWith(':')));
        Assert.All(steps.Where(s => s.Action == "push"), s => Assert.Equal("wip", s.Branch));
    }
}
