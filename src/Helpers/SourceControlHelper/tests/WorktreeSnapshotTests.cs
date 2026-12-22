using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>Confirm re-scans the planned worktrees and refuses the whole token when any of them changed since the plan.</summary>
public sealed class WorktreeSnapshotTests
{
    private sealed class Git(Dictionary<string, GitResult> answers) : IGitRunner
    {
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            var key = workingDirectory + "|" + string.Join(' ', arguments);
            Calls.Add(key);
            return Task.FromResult(answers.TryGetValue(key, out var result) ? result : new GitResult(true, 0, string.Empty));
        }
    }

    private const string Repo = "C:/repo";
    private const string Wt = "C:/repo-wt/feature";

    private static Dictionary<string, GitResult> CleanMerged() => new()
    {
        [Repo + "|worktree list --porcelain"] = new(true, 0, $"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature\n\n"),
        [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, string.Empty),
        [Wt + "|status --porcelain --ignore-submodules=all"] = new(true, 0, string.Empty),
        [Wt + "|rev-parse HEAD"] = new(true, 0, "abc123\n"),
        [Repo + "|merge-base --is-ancestor feature wip"] = new(true, 0, string.Empty),
        [Wt + "|submodule status --recursive"] = new(true, 0, string.Empty),
    };

    [Fact]
    public async Task ConfirmRunsWhenNothingChangedSincePlan()
    {
        var service = new SourceControlService(new Git(CleanMerged()));
        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        var result = await service.ConfirmAsync(outcome.Sequence!.Token);

        Assert.True(result.Ok, result.Output);
    }

    [Fact]
    public async Task ConfirmRefusesWhenTheBranchMovedAfterPlan()
    {
        var answers = CleanMerged();
        var git = new Git(answers);
        var service = new SourceControlService(git);
        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        answers[Wt + "|rev-parse HEAD"] = new(true, 0, "def456\n");
        var result = await service.ConfirmAsync(outcome.Sequence!.Token);

        Assert.False(result.Ok);
        Assert.Contains("changed since planning", result.Output);
        Assert.DoesNotContain(git.Calls, c => c.Contains("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConfirmRefusesWhenTheWorktreeBecameDirtyAfterPlan()
    {
        var answers = CleanMerged();
        var git = new Git(answers);
        var service = new SourceControlService(git);
        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        answers[Wt + "|status --porcelain --ignore-submodules=all"] = new(true, 0, " M file\n");
        var result = await service.ConfirmAsync(outcome.Sequence!.Token);

        Assert.False(result.Ok);
        Assert.Contains("changed since planning", result.Output);
    }

    [Fact]
    public async Task ConfirmRefusesWhenTheWorktreeIsGoneAfterPlan()
    {
        var answers = CleanMerged();
        var git = new Git(answers);
        var service = new SourceControlService(git);
        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        answers[Repo + "|worktree list --porcelain"] = new(true, 0, string.Empty);
        var result = await service.ConfirmAsync(outcome.Sequence!.Token);

        Assert.False(result.Ok);
        Assert.Contains("changed since planning", result.Output);
    }
}
