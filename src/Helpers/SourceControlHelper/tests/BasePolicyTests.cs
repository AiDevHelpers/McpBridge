using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>
/// The base is the repo's main worktree. Switching it to another branch, or creating a branch in it, asks at High; the same
/// actions in a linked worktree do not. The check does not depend on a rules file.
/// </summary>
public sealed class BasePolicyTests
{
    private static readonly string Base = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "bp-base"));
    private static readonly string Linked = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "bp-linked"));

    private sealed class Runner(string baseBranch = "wip") : IGitRunner
    {
        public string Listing { get; set; } = Porcelain($"{Base}|{baseBranch}", $"{Linked}|feat/x");

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            GitResult result = arguments[0] switch
            {
                "worktree" when arguments[1] == "list" => new GitResult(true, 0, Listing),
                "rev-parse" when arguments.Contains("--abbrev-ref") => new GitResult(true, 0, "wip\n"),
                _ => new GitResult(true, 0, string.Empty),
            };
            return Task.FromResult(result);
        }
    }

    // Each entry is "folder|branch"; an empty branch is a bare entry. git prints folders with forward slashes.
    private static string Porcelain(params string[] entries) =>
        string.Concat(entries.Select(e =>
        {
            var parts = e.Split('|');
            var folder = parts[0].Replace('\\', '/');
            return $"worktree {folder}\n" + (parts[1].Length == 0 ? "bare\n\n" : $"HEAD 0000000000000000000000000000000000000000\nbranch refs/heads/{parts[1]}\n\n");
        }));

    private static SourceControlService Service(Runner runner) => new(runner);

    [Theory]
    [InlineData("switch")]
    [InlineData("create_branch")]
    public async Task ChangingTheBaseFolderBranch_AsksAtHigh_WithNoRulesFile(string action)
    {
        var service = Service(new Runner());

        var plan = await service.PlanAsync(Base, action, branch: "other");

        Assert.True(service.IsDestructive(plan.Token));
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("create_branch")]
    public async Task TheSameActionInALinkedWorktree_IsLow(string action)
    {
        var service = Service(new Runner());

        var plan = await service.PlanAsync(Linked, action, branch: "other");

        Assert.False(service.IsDestructive(plan.Token));
    }

    [Fact]
    public async Task SwitchingTheBaseFolderToItsOwnBranch_IsLow()
    {
        var service = Service(new Runner());

        Assert.False(service.IsDestructive((await service.PlanAsync(Base, "switch", branch: "wip")).Token));
    }

    [Fact]
    public async Task ASwitchStepInASequence_IsCheckedLikeASingleSwitch()
    {
        var service = Service(new Runner());

        var inBase = await service.PlanSequenceAsync(Base, ["stash_push", "switch"], branch: "other");
        var inLinked = await service.PlanSequenceAsync(Linked, ["stash_push", "switch"], branch: "other");

        Assert.True(service.IsDestructive(inBase.Token));
        Assert.False(service.IsDestructive(inLinked.Token));
    }

    [Fact]
    public async Task DeletingTheBaseBranch_AsksAtHigh_AndSoDoesAnyDelete()
    {
        var service = Service(new Runner());

        Assert.True(service.IsDestructive((await service.PlanAsync(Linked, "delete_branch", branch: "wip")).Token));
    }

    [Fact]
    public async Task RemovingALinkedWorktree_IsLow_AndTheBaseFolderCannotBeRemoved()
    {
        var service = Service(new Runner());

        var plan = await service.PlanAsync(Base, "worktree_remove", path: Linked);
        Assert.False(service.IsDestructive(plan.Token));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(Linked, "worktree_remove", path: Base));
    }

    [Fact]
    public async Task ABareRepoHasNoBaseBranch_SoALinkedSwitchStaysLow()
    {
        var runner = new Runner { Listing = Porcelain($"{Base}|", $"{Linked}|feat/x") };
        var service = Service(runner);

        Assert.False(service.IsDestructive((await service.PlanAsync(Linked, "switch", branch: "other")).Token));
    }

    [Fact]
    public async Task IfTheBaseChangesBetweenPlanAndConfirm_ConfirmRefusesAWriteThatWasPlannedLow()
    {
        var runner = new Runner();
        var service = Service(runner);
        var plan = await service.PlanAsync(Linked, "switch", branch: "other");
        Assert.False(service.IsDestructive(plan.Token));

        // The folder planned from is now the main worktree, so the switch is a base change that was never approved at High.
        runner.Listing = Porcelain($"{Linked}|feat/x", $"{Base}|wip");
        var refused = await service.ConfirmAsync(plan.Token);

        Assert.False(refused.Ok);
        Assert.Contains("base", refused.Output, StringComparison.OrdinalIgnoreCase);
    }
}
