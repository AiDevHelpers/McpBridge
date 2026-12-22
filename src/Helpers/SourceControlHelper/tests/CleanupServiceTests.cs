using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>PlanCleanupAsync through the token flow: one token for removals and deletes, refusals with no token, and confirm-time ancestry.</summary>
public sealed class CleanupServiceTests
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
        [Repo + "|merge-base --is-ancestor feature wip"] = new(true, 0, string.Empty),
        [Wt + "|submodule status --recursive"] = new(true, 0, string.Empty),
    };

    [Fact]
    public async Task CleanMergedWorktreeGetsOneTokenWithRemovalThenDelete()
    {
        var git = new Git(CleanMerged());
        var service = new SourceControlService(git);

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.NotNull(outcome.Sequence);
        Assert.Equal(["worktree_remove", "delete_branch"], outcome.Sequence!.Steps.Select(s => s.Action).ToList());
        Assert.Empty(outcome.Refusals);
    }

    [Fact]
    public async Task DirtySubmoduleWorktreeGetsNoTokenAndARefusal()
    {
        var answers = CleanMerged();
        answers[Wt + "|submodule status --recursive"] = new(true, 0, " 1111 external/A (heads/wip)\n");
        answers[Path.Combine(Wt, "external/A") + "|status --porcelain"] = new(true, 0, " M file\n");
        var service = new SourceControlService(new Git(answers));

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.Null(outcome.Sequence);
        Assert.Contains(outcome.Refusals, r => r.Reason.Contains("submodule"));
    }

    [Fact]
    public async Task ConfirmDeletesTheBranchWhileItIsStillMerged()
    {
        var git = new Git(CleanMerged());
        var service = new SourceControlService(git);
        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        var result = await service.ConfirmAsync(outcome.Sequence!.Token);

        Assert.True(result.Ok, result.Output);
        Assert.Contains(Repo + "|branch -D feature", git.Calls);
    }

    [Fact]
    public async Task ConfirmRefusesTheDeleteWhenTheBranchIsNoLongerMerged()
    {
        var answers = CleanMerged();
        var git = new Git(answers);
        var service = new SourceControlService(git);
        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        answers[Repo + "|merge-base --is-ancestor feature wip"] = new(false, 1, string.Empty);
        var result = await service.ConfirmAsync(outcome.Sequence!.Token);

        Assert.False(result.Ok);
        Assert.DoesNotContain(Repo + "|branch -D feature", git.Calls);
    }
}
