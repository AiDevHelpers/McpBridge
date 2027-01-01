using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>Where a new worktree goes: one folder per branch under the configured root, and nothing outside it.</summary>
public sealed class WorktreePathTests : IDisposable
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wtroot"));

    private readonly string _repo = Path.Combine(Path.GetTempPath(), "wtp-" + Guid.NewGuid().ToString("N"));

    public WorktreePathTests() => Directory.CreateDirectory(Path.Combine(_repo, ".aidevhelpers"));

    public void Dispose() => Directory.Delete(_repo, recursive: true);

    [Fact]
    public void ABranchBecomesOneFolderUnderTheRoot()
    {
        Assert.Equal(Path.Combine(Root, "ournewbranch"), WorktreePaths.Folder(Root, "ournewbranch"));
        Assert.Equal(Path.Combine(Root, "feat-x"), WorktreePaths.Folder(Root, "feat/x"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("feat/../x")]
    [InlineData("..")]
    [InlineData(".hidden")]
    [InlineData("a:b")]
    [InlineData("a*b")]
    [InlineData("C:\\evil")]
    public void ANameThatCannotBeASingleFolderIsRefused(string branch)
    {
        Assert.Throws<ArgumentException>(() => WorktreePaths.Folder(Root, branch));
    }

    [Fact]
    public void IsUnder_MatchesWholeFoldersOnly_AndIgnoresCase()
    {
        Assert.True(WorktreePaths.IsUnder(Root, Path.Combine(Root, "a")));
        Assert.True(WorktreePaths.IsUnder(Root.ToUpperInvariant(), Path.Combine(Root, "a")));
        Assert.False(WorktreePaths.IsUnder(Root, Root + "2"));
        Assert.False(WorktreePaths.IsUnder(Root, Path.Combine(Root + "2", "a")));
        Assert.False(WorktreePaths.IsUnder(Root, Root));
        Assert.False(WorktreePaths.IsUnder(Root, Path.Combine(Root, "..", "elsewhere")));
    }

    [Fact]
    public void TheRepoRootWinsOverTheMachineRoot()
    {
        var machine = Path.Combine(Path.GetTempPath(), "machine-wt");
        var repoRoot = Path.Combine(Path.GetTempPath(), "repo-wt");
        Assert.Equal(repoRoot, WorktreePaths.Root(repoRoot, machine));
        Assert.Equal(machine, WorktreePaths.Root(null, machine));
        Assert.Equal(machine, WorktreePaths.Root("  ", machine));
        Assert.Null(WorktreePaths.Root(null, null));
    }

    private sealed class OkRunner : IGitRunner
    {
        // No local branch exists in these tests, so a new branch is created (-b).
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(arguments is ["rev-parse", "--verify", "-q", var ref_] && ref_.StartsWith("refs/heads/", StringComparison.Ordinal)
                ? new GitResult(false, 1, string.Empty)
                : new GitResult(true, 0, string.Empty));
    }

    private sealed class RulesWithRoot(string repo, string? worktreeRoot) : IRepoRulesSource
    {
        public (string Root, EffectiveRules Rules)? For(string folder) =>
            (repo, new EffectiveRules(RepoRules.Empty with { WorktreeRoot = worktreeRoot }, null));
    }

    private SourceControlService Service(string? repoRoot, string? machineRoot) =>
        new(new OkRunner(), new RulesWithRoot(_repo, repoRoot), machineWorktreeRoot: () => machineRoot);

    [Fact]
    public async Task WorktreeAddWithNoPath_UsesTheBranchFolderUnderTheRepoRoot()
    {
        var plan = await Service(Root, "ignored-machine-root").PlanAsync(_repo, "worktree_add", branch: "feat/x");

        Assert.Equal(["worktree", "add", "--no-track", "-b", "feat/x", Path.Combine(Root, "feat-x")], plan.Arguments);
    }

    [Fact]
    public async Task WorktreeAddWithNoPath_FallsBackToTheMachineRoot()
    {
        var plan = await Service(null, Root).PlanAsync(_repo, "worktree_add", branch: "ournewbranch");

        Assert.Equal(Path.Combine(Root, "ournewbranch"), plan.Arguments[^1]);
    }

    [Fact]
    public async Task WorktreeAddWithNoPathAndNoRoot_IsRefused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service(null, null).PlanAsync(_repo, "worktree_add", branch: "feat/x"));
    }

    [Fact]
    public async Task WorktreeAddOutsideTheRoot_IsRefused_AndInsideItIsAllowed()
    {
        var service = Service(Root, null);

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_repo, "worktree_add", branch: "feat/x", path: Root + "2"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_repo, "worktree_add", branch: "feat/x", path: Path.Combine(Root, "..", "elsewhere")));
        Assert.NotNull(await service.PlanAsync(_repo, "worktree_add", branch: "feat/x", path: Path.Combine(Root, "mine")));
    }

    [Fact]
    public async Task WorktreeAddOntoAFolderThatExists_IsRefused()
    {
        var root = Path.Combine(_repo, "wt");
        Directory.CreateDirectory(Path.Combine(root, "feat-x"));
        File.WriteAllText(Path.Combine(root, "feat-x", "taken.txt"), "x");

        await Assert.ThrowsAsync<ArgumentException>(() => Service(root, null).PlanAsync(_repo, "worktree_add", branch: "feat/x"));
    }

    [Fact]
    public async Task WorktreeAddFrom_StartsTheNewBranchAtThatRef()
    {
        var plan = await Service(Root, null).PlanAsync(_repo, "worktree_add", branch: "feat/x", from: "origin/main");

        Assert.Equal(["worktree", "add", "--no-track", "-b", "feat/x", Path.Combine(Root, "feat-x"), "origin/main"], plan.Arguments);
    }

    private sealed class BaseOnMainRunner(string repo) : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(arguments.Count >= 2 && arguments[0] == "worktree" && arguments[1] == "list"
                ? new GitResult(true, 0, $"worktree {repo}\nbranch refs/heads/main\n\n")
                : new GitResult(true, 0, string.Empty));
    }

    [Fact]
    public async Task WorktreeAddWithNoFrom_StartsAtTheBaseBranch()
    {
        var service = new SourceControlService(new BaseOnMainRunner(_repo), new RulesWithRoot(_repo, Root));

        var plan = await service.PlanAsync(_repo, "worktree_add", branch: "feat/x");

        Assert.Equal(["worktree", "add", "--no-track", "-b", "feat/x", Path.Combine(Root, "feat-x"), "main"], plan.Arguments);
    }

    [Fact]
    public async Task WorktreeAddFrom_IsRefusedWhenItIsNotARef()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service(Root, null).PlanAsync(_repo, "worktree_add", branch: "feat/x", from: "bad..ref"));
    }

    [Fact]
    public async Task From_IsRefusedForAnyActionOtherThanWorktreeAdd()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service(Root, null).PlanAsync(_repo, "create_branch", branch: "feat/x", from: "origin/main"));
    }

    [Fact]
    public void WorktreeAddFromIsOptionalInBuildArguments()
    {
        Assert.Equal(["worktree", "add", "--no-track", "-b", "feat/y", "../wt"], SourceControlService.BuildArguments("worktree_add", null, null, "feat/y", null, "../wt"));
        Assert.Equal(["worktree", "add", "--no-track", "-b", "feat/y", "../wt", "v1.2.3"], SourceControlService.BuildArguments("worktree_add", null, null, "feat/y", null, "../wt", null, "v1.2.3"));
    }

    [Fact]
    public void WorktreeRootInRepoRulesRoundTrips_AndCountsAsARule()
    {
        var rules = RepoRules.Empty with { WorktreeRoot = Root };
        Assert.False(rules.IsEmpty);

        RepoRulesFile.Write(_repo, rules);

        Assert.Equal(Root, RepoRulesFile.Read(_repo).WorktreeRoot);
    }
}
