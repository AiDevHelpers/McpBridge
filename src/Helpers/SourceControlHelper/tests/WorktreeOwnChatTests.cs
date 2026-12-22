using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>A cleanup run by the owning chat may remove its own worktree; another active chat's worktree is still refused at plan and at confirm.</summary>
public sealed class WorktreeOwnChatTests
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

    private static Dictionary<string, GitResult> CleanMerged() => new()
    {
        [Repo + "|worktree list --porcelain"] = new(true, 0, $"worktree {Wt}\nHEAD abc\nbranch refs/heads/feature\n\n"),
        [Wt + "|status --porcelain --ignore-submodules=none"] = new(true, 0, string.Empty),
        [Wt + "|status --porcelain --ignore-submodules=all"] = new(true, 0, string.Empty),
        [Repo + "|merge-base --is-ancestor feature wip"] = new(true, 0, string.Empty),
        [Wt + "|submodule status --recursive"] = new(true, 0, string.Empty),
    };

    [Fact]
    public async Task PlanAllowsTheOwningChatToRemoveItsOwnWorktree()
    {
        var owners = new WorktreeOwners(_ => true);
        owners.Record(Wt, "chat-1");
        var service = new SourceControlService(new Git(CleanMerged()), owners: owners);

        var outcome = await service.PlanCleanupAsync(Repo, [Wt], chatId: "chat-1");

        Assert.NotNull(outcome.Sequence);
    }

    [Fact]
    public async Task PlanRefusesAnotherActiveChatsWorktreeEvenWhenPlannedByAnotherChat()
    {
        var owners = new WorktreeOwners(_ => true);
        owners.Record(Wt, "chat-1");
        var service = new SourceControlService(new Git(CleanMerged()), owners: owners);

        var outcome = await service.PlanCleanupAsync(Repo, [Wt], chatId: "chat-2");

        Assert.Null(outcome.Sequence);
        Assert.Contains(outcome.Refusals, r => r.Reason.Contains("active chat"));
    }

    [Fact]
    public async Task ConfirmAllowsTheOwningChatToRemoveItsOwnWorktree()
    {
        var owners = new WorktreeOwners(_ => true);
        owners.Record(Wt, "chat-1");
        var service = new SourceControlService(new Git(CleanMerged()), owners: owners);
        var outcome = await service.PlanCleanupAsync(Repo, [Wt], chatId: "chat-1");

        var result = await service.ConfirmAsync(outcome.Sequence!.Token, chatId: "chat-1");

        Assert.True(result.Ok, result.Output);
    }

    [Fact]
    public async Task ConfirmRefusesAnotherActiveChatsWorktree()
    {
        var owners = new WorktreeOwners(_ => true);
        owners.Record(Wt, "chat-1");
        var service = new SourceControlService(new Git(CleanMerged()), owners: owners);
        var outcome = await service.PlanCleanupAsync(Repo, [Wt], chatId: "chat-1");

        var result = await service.ConfirmAsync(outcome.Sequence!.Token, chatId: "chat-2");

        Assert.False(result.Ok);
        Assert.Contains("active chat", result.Output);
    }
}
