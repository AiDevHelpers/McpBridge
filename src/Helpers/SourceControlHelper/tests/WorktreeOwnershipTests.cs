using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>Worktree ownership: a cleanup never removes a worktree whose owning chat is still active, the owner shows in the scan, confirm re-checks it, and a second open worktree per chat needs a yes.</summary>
public sealed class WorktreeOwnershipTests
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
    public async Task ScanShowsTheOwnerAndWhetherItIsActive()
    {
        var owners = new WorktreeOwners(s => s == "chat-1");
        owners.Record(Wt, "chat-1");

        var scan = await CleanupScanner.ScanAsync(new Git(CleanMerged()), Repo, "wip", default, owners);

        var worktree = Assert.Single(scan.Worktrees);
        Assert.Equal("chat-1", worktree.Owner);
        Assert.True(worktree.OwnerActive);
    }

    [Fact]
    public async Task PlanRefusesTheWorktreeOfAnActiveChat()
    {
        var owners = new WorktreeOwners(_ => true);
        owners.Record(Wt, "chat-1");
        var service = new SourceControlService(new Git(CleanMerged()), owners: owners);

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.Null(outcome.Sequence);
        Assert.Contains(outcome.Refusals, r => r.Reason.Contains("active chat"));
    }

    [Fact]
    public async Task PlanAllowsTheWorktreeOfAChatThatEnded()
    {
        var owners = new WorktreeOwners(_ => false);
        owners.Record(Wt, "chat-1");
        var service = new SourceControlService(new Git(CleanMerged()), owners: owners);

        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        Assert.NotNull(outcome.Sequence);
    }

    [Fact]
    public async Task ConfirmRefusesWhenTheOwnerBecomesActiveAfterPlanning()
    {
        var live = new HashSet<string>(StringComparer.Ordinal);
        var owners = new WorktreeOwners(live.Contains);
        owners.Record(Wt, "chat-1");
        var git = new Git(CleanMerged());
        var service = new SourceControlService(git, owners: owners);
        var outcome = await service.PlanCleanupAsync(Repo, [Wt]);

        live.Add("chat-1");
        var result = await service.ConfirmAsync(outcome.Sequence!.Token);

        Assert.False(result.Ok);
        Assert.Contains("active chat", result.Output);
        Assert.DoesNotContain(git.Calls, c => c.Contains("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public void NoRefusalWhenTheChatHasNoOpenWorktree()
    {
        var owners = new WorktreeOwners(_ => true);

        Assert.Null(owners.SecondWorktreeRefusal("chat-1", approved: false, exists: _ => true));
    }

    [Fact]
    public void SecondWorktreeIsRefusedAndNamesTheExistingOne()
    {
        var owners = new WorktreeOwners(_ => true);
        owners.Record("C:/repo-wt/a", "chat-1");

        Assert.Equal(Path.GetFullPath("C:/repo-wt/a"), owners.SecondWorktreeRefusal("chat-1", approved: false, exists: _ => true));
    }

    [Fact]
    public void SecondWorktreeProceedsWithAChatApproval()
    {
        var owners = new WorktreeOwners(_ => true);
        owners.Record("C:/repo-wt/a", "chat-1");

        Assert.Null(owners.SecondWorktreeRefusal("chat-1", approved: true, exists: _ => true));
    }

    [Fact]
    public void SecondWorktreeIgnoresOtherChatsAndRemovedFolders()
    {
        var owners = new WorktreeOwners(_ => true);
        owners.Record("C:/repo-wt/a", "chat-2");
        Assert.Null(owners.SecondWorktreeRefusal("chat-1", approved: false, exists: _ => true));

        owners.Record("C:/repo-wt/b", "chat-1");
        Assert.Null(owners.SecondWorktreeRefusal("chat-1", approved: false, exists: _ => false));
    }

    [Fact]
    public async Task WorktreeStepsReportAddAndRemoveSoTheCallerCanRecordOwners()
    {
        var service = new SourceControlService(new Git(new()));
        var add = await service.PlanAsync(Repo, "worktree_add", branch: "feat/x", path: "C:/repo-wt/feat-x", from: "wip");

        var steps = service.WorktreeStepsOf(add.Token);

        Assert.Equal([("worktree_add", Path.GetFullPath("C:/repo-wt/feat-x"))], steps);
    }
}
