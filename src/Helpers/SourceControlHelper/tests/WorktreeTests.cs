using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>worktree_add, worktree_remove and delete_branch with mergedInto: argv, path checks, the ancestor check and the VS Code route.</summary>
public sealed class WorktreeTests : IDisposable
{
    private static readonly string Repo = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wt-repo"));
    private static readonly string Other = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wt-other"));

    private readonly string _root = Path.Combine(Path.GetTempPath(), "wt-" + Guid.NewGuid().ToString("N"));

    public WorktreeTests() => Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Runner(bool ancestor = true, string worktrees = "", string submodules = "", string dirty = "") : IGitRunner
    {
        public bool Ancestor { get; set; } = ancestor;
        public string Submodules { get; set; } = submodules;
        public bool FailCommit { get; set; }
        public List<string> Calls { get; } = [];
        public List<(string Dir, string Line)> Invocations { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            var line = string.Join(' ', arguments);
            Calls.Add(line);
            Invocations.Add((workingDirectory, line));
            GitResult result = arguments[0] switch
            {
                "worktree" when arguments[1] == "list" => new GitResult(true, 0, worktrees),
                "merge-base" => new GitResult(Ancestor, Ancestor ? 0 : 1, string.Empty),
                "submodule" when arguments[1] == "status" => new GitResult(true, 0, Submodules),
                "commit" when FailCommit => new GitResult(false, 1, "commit failed"),
                "status" => new GitResult(true, 0, dirty),
                _ => new GitResult(true, 0, string.Empty),
            };
            return Task.FromResult(result);
        }
    }

    private sealed class Router : IVsCodeWriteRouter
    {
        public int Calls { get; private set; }

        public Task<GitResult?> TryRunAsync(string repoPath, string vsCodeAction, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<GitResult?>(new GitResult(true, 0, "{}"));
        }
    }

    private static string Listing(params string[] paths) => string.Join('\n', paths.Select(p => "worktree " + p)) + "\n";

    [Fact]
    public void WorktreeAddCreatesANewBranchAtThePath()
    {
        Assert.Equal(["worktree", "add", "--no-track", "-b", "feat/y", "../wt"], SourceControlService.BuildArguments("worktree_add", null, null, "feat/y", null, "../wt"));
    }

    [Fact]
    public void WorktreeAddNeedsAPathAndABranch()
    {
        Assert.Throws<ArgumentException>(() => SourceControlService.BuildArguments("worktree_add", null, null, "feat/y", null, null));
        Assert.Throws<ArgumentException>(() => SourceControlService.BuildArguments("worktree_add", null, null, null, null, "../wt"));
    }

    [Fact]
    public void ForceDeleteWithMergedIntoUsesCapitalD()
    {
        Assert.Equal(["branch", "-D", "feat/x"], SourceControlService.BuildArguments("delete_branch", null, null, "feat/x", null, null, "wip"));
    }

    [Fact]
    public async Task RemoveOfTheMainWorktreeIsRefused()
    {
        var runner = new Runner(worktrees: Listing(Repo, Other));
        var service = new SourceControlService(runner);

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(Repo, "worktree_remove", path: Repo));
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RemoveOfTheCurrentWorktreeIsRefused()
    {
        var runner = new Runner(worktrees: Listing(Other, Repo));
        var service = new SourceControlService(runner);

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(Repo, "worktree_remove", path: Repo));
    }

    [Fact]
    public async Task RemoveOfAnUnlistedPathIsRefused()
    {
        var service = new SourceControlService(new Runner(worktrees: Listing(Repo)));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(Repo, "worktree_remove", path: Other));
    }

    [Fact]
    public async Task WorktreeAddInitsSubmodulesInTheNewWorktree()
    {
        var runner = new Runner();
        var service = new SourceControlService(runner);

        var planned = await service.PlanAsync(Repo, "worktree_add", branch: "feat/y", path: Other);
        var confirm = await service.ConfirmAsync(planned.Token);

        Assert.True(confirm.Ok);
        Assert.Contains((Other, "submodule update --init --recursive"), runner.Invocations);
    }

    [Fact]
    public async Task WorktreeRemoveDeinitsSubmodulesBeforeRemoving()
    {
        var runner = new Runner(worktrees: Listing(Repo, Other), submodules: " 1234abc external/AgentHelpers (heads/main)\n");
        var service = new SourceControlService(runner);

        var planned = await service.PlanAsync(Repo, "worktree_remove", path: Other);
        var confirm = await service.ConfirmAsync(planned.Token);

        Assert.True(confirm.Ok);
        var deinit = runner.Invocations.FindIndex(i => i.Dir == Other && i.Line == "submodule deinit -f --all");
        var remove = runner.Invocations.FindIndex(i => i.Line == "worktree remove --force " + Other);
        Assert.True(deinit >= 0);
        Assert.True(deinit < remove);
    }

    [Fact]
    public async Task WorktreeRemoveSkipsUninitializedSubmodules()
    {
        // An uninitialized submodule (status "-") has no checkout; git in its folder would read the parent repo.
        var runner = new Runner(worktrees: Listing(Repo, Other), submodules: "-1234abc external/AgentHelpers\n", dirty: " M file.cs\n");
        var service = new SourceControlService(runner);

        var planned = await service.PlanAsync(Repo, "worktree_remove", path: Other);
        var confirm = await service.ConfirmAsync(planned.Token);

        Assert.True(confirm.Ok);
        Assert.Contains(runner.Calls, c => c == "worktree remove --force " + Other);
    }

    [Fact]
    public async Task WorktreeRemoveRefusesWhenASubmoduleHasChanges()
    {
        var runner = new Runner(worktrees: Listing(Repo, Other), submodules: " 1234abc external/AgentHelpers (heads/main)\n", dirty: " M file.cs\n");
        var service = new SourceControlService(runner);

        var planned = await service.PlanAsync(Repo, "worktree_remove", path: Other);
        var confirm = await service.ConfirmAsync(planned.Token);

        Assert.False(confirm.Ok);
        Assert.DoesNotContain(runner.Calls, c => c == "worktree remove " + Other);
    }

    [Fact]
    public async Task WorktreeRemoveCommitsMovedSubmodulePointersFirst()
    {
        // "+" means the submodule is checked out at a commit other than the one the worktree's superproject records.
        var runner = new Runner(worktrees: Listing(Repo, Other), submodules: "+1234abc external/AgentHelpers (heads/main)\n");
        var service = new SourceControlService(runner);

        var planned = await service.PlanAsync(Repo, "worktree_remove", path: Other);
        Assert.Equal(["external/AgentHelpers"], planned.PointerSync);

        var confirm = await service.ConfirmAsync(planned.Token);

        Assert.True(confirm.Ok);
        var add = runner.Invocations.FindIndex(i => i.Dir == Other && i.Line == "add -- external/AgentHelpers");
        var commit = runner.Invocations.FindIndex(i => i.Dir == Other && i.Line.StartsWith("commit -m Update external/AgentHelpers pointer", StringComparison.Ordinal));
        var remove = runner.Invocations.FindIndex(i => i.Line == "worktree remove --force " + Other);
        Assert.True(add >= 0 && commit > add && remove > commit);
    }

    [Fact]
    public async Task AFailedPointerCommit_LeavesTheSubmodulesInitialized()
    {
        var runner = new Runner(worktrees: Listing(Repo, Other), submodules: "+1234abc external/AgentHelpers (heads/main)\n") { FailCommit = true };
        var service = new SourceControlService(runner);

        var planned = await service.PlanAsync(Repo, "worktree_remove", path: Other);
        var confirm = await service.ConfirmAsync(planned.Token);

        Assert.False(confirm.Ok);
        Assert.DoesNotContain(runner.Invocations, i => i.Line == "submodule deinit -f --all");
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("worktree remove", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SubmodulesThatMovedBetweenPlanAndConfirm_RefuseTheRemove()
    {
        var runner = new Runner(worktrees: Listing(Repo, Other), submodules: " 1234abc external/AgentHelpers (heads/main)\n");
        var service = new SourceControlService(runner);
        var planned = await service.PlanAsync(Repo, "worktree_remove", path: Other);

        // A commit was made in the submodule after planning: the pointer to record is not the one that was approved.
        runner.Submodules = "+9999abc external/AgentHelpers (heads/main)\n";
        var confirm = await service.ConfirmAsync(planned.Token);

        Assert.False(confirm.Ok);
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("worktree remove", StringComparison.Ordinal));
        Assert.DoesNotContain(runner.Invocations, i => i.Line == "submodule deinit -f --all");
    }

    [Fact]
    public async Task RemoveOfAListedLinkedWorktreeIsPlanned()
    {
        var service = new SourceControlService(new Runner(worktrees: Listing(Repo, Other)));

        var planned = await service.PlanAsync(Repo, "worktree_remove", path: Other);

        Assert.Equal(["worktree", "remove", Other], planned.Arguments);
    }

    [Fact]
    public async Task ForceDeleteIsRefusedWhenTheBranchIsNotAnAncestor()
    {
        var service = new SourceControlService(new Runner(ancestor: false));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(Repo, "delete_branch", branch: "feat/x", mergedInto: "wip"));
    }

    [Fact]
    public async Task ForceDeleteIsRecheckedAtConfirm()
    {
        var runner = new Runner(ancestor: true);
        var service = new SourceControlService(runner);
        var planned = await service.PlanAsync(Repo, "delete_branch", branch: "feat/x", mergedInto: "wip");

        // The branch moved to a commit that is no longer an ancestor of wip, between plan and confirm.
        runner.Ancestor = false;
        var confirm = await service.ConfirmAsync(planned.Token);

        Assert.False(confirm.Ok);
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("branch -D", StringComparison.Ordinal));
    }

    [Fact]
    public void CommitIsRefusedWhenTheBranchIsUnknown()
    {
        var rules = new EffectiveRules(RepoRules.Empty with { ProtectedBranches = ["main"] }, null);

        var refusal = RuleGuard.Check(rules, "commit", null, null);

        Assert.NotNull(refusal);
    }

    [Fact]
    public void CommitOnAKnownUnprotectedBranchIsAllowed()
    {
        var rules = new EffectiveRules(RepoRules.Empty with { ProtectedBranches = ["main"] }, null);

        Assert.Null(RuleGuard.Check(rules, "commit", null, "feat/x"));
    }

    [Fact]
    public async Task ForceDeleteStaysOnGitAndNeverReachesVsCode()
    {
        var router = new Router();
        var service = new SourceControlService(new Runner(), null, router);
        var planned = await service.PlanAsync(Repo, "delete_branch", branch: "feat/x", mergedInto: "wip");

        _ = await service.ConfirmAsync(planned.Token);

        Assert.Equal(0, router.Calls);
    }
}

