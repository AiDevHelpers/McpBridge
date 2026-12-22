using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>The scan reports prunable worktrees, unpushed submodule commits, pointer mismatches and submodule branches; the planner refuses the first two.</summary>
public sealed class WorktreeScanGapTests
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
    private static readonly string Sub = Path.Combine(Wt, "external/A");

    private static Dictionary<string, GitResult> CleanMerged(string submoduleStatus = "") => new()
    {
        [Repo + "|worktree list --porcelain"] = new(true, 0, $"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature\n\n"),
        [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, string.Empty),
        [Wt + "|status --porcelain --ignore-submodules=all"] = new(true, 0, string.Empty),
        [Wt + "|rev-parse HEAD"] = new(true, 0, "abc123\n"),
        [Repo + "|merge-base --is-ancestor feature wip"] = new(true, 0, string.Empty),
        [Wt + "|submodule status --recursive"] = new(true, 0, submoduleStatus),
    };

    [Fact]
    public async Task ScanReportsAPrunableWorktree()
    {
        var answers = CleanMerged();
        answers[Repo + "|worktree list --porcelain"] = new(true, 0, $"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature\nprunable gitdir file points to non-existent location\n\n");

        var scan = await CleanupScanner.ScanAsync(new Git(answers), Repo);

        Assert.True(Assert.Single(scan.Worktrees).Prunable);
    }

    [Fact]
    public async Task ScanCountsSubmoduleCommitsNotOnAnyRemote()
    {
        var answers = CleanMerged(" 1111 external/A (heads/feat/s)\n");
        answers[Sub + "|rev-list --count HEAD --not --remotes"] = new(true, 0, "2\n");

        var scan = await CleanupScanner.ScanAsync(new Git(answers), Repo);

        Assert.Equal(2, Assert.Single(Assert.Single(scan.Worktrees).Submodules).Unpushed);
    }

    [Fact]
    public async Task ScanFlagsASubmodulePointerThatDiffersFromTheCommitCheckedOut()
    {
        var answers = CleanMerged("+1111 external/A (heads/feat/s)\n");

        var scan = await CleanupScanner.ScanAsync(new Git(answers), Repo);

        Assert.True(Assert.Single(Assert.Single(scan.Worktrees).Submodules).PointerMismatch);
    }

    [Fact]
    public async Task ScanSaysWhetherASubmoduleIsOnTheWorktreeBranch()
    {
        var sameBranch = CleanMerged(" 1111 external/A (heads/feature)\n");
        sameBranch[Sub + "|rev-parse --abbrev-ref HEAD"] = new(true, 0, "feature\n");
        var otherBranch = CleanMerged(" 1111 external/A (heads/feat/s)\n");
        otherBranch[Sub + "|rev-parse --abbrev-ref HEAD"] = new(true, 0, "feat/s\n");

        var same = await CleanupScanner.ScanAsync(new Git(sameBranch), Repo);
        var other = await CleanupScanner.ScanAsync(new Git(otherBranch), Repo);

        Assert.True(Assert.Single(Assert.Single(same.Worktrees).Submodules).OnWorktreeBranch);
        Assert.False(Assert.Single(Assert.Single(other.Worktrees).Submodules).OnWorktreeBranch);
    }

    [Fact]
    public async Task PlanRefusesAPrunableWorktree()
    {
        var answers = CleanMerged();
        answers[Repo + "|worktree list --porcelain"] = new(true, 0, $"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature\nprunable gitdir file points to non-existent location\n\n");
        var service = new SourceControlService(new Git(answers));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.Null(outcome.Sequence);
        Assert.Contains(outcome.Refusals, r => r.Reason.Contains("folder is missing"));
    }

    [Fact]
    public async Task PlanRefusesAWorktreeWithSubmoduleCommitsNotOnAnyRemote()
    {
        var answers = CleanMerged(" 1111 external/A (heads/feat/s)\n");
        answers[Sub + "|rev-list --count HEAD --not --remotes"] = new(true, 0, "1\n");
        var service = new SourceControlService(new Git(answers));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.Null(outcome.Sequence);
        Assert.Contains(outcome.Refusals, r => r.Reason.Contains("not on any remote"));
    }
}
