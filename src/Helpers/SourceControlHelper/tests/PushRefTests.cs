using AiDevHelpers.Common;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>push with a destination ref (pushRef): argv, validation and the rules check on the destination.</summary>
public sealed class PushRefTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "push-ref-" + Guid.NewGuid().ToString("N"));

    public PushRefTests() => Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Runner : IGitRunner
    {
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add(string.Join(' ', arguments));
            // status reads a clean tree, so the commit-first check passes.
            return Task.FromResult(arguments is ["rev-parse", "--abbrev-ref", "HEAD"] ? new GitResult(true, 0, "feat/x\n")
                : arguments[0] == "status" ? new GitResult(true, 0, string.Empty)
                : new GitResult(true, 0, "aaa\n"));
        }
    }

    private sealed class Source(string root, EffectiveRules rules) : IRepoRulesSource
    {
        public (string Root, EffectiveRules Rules)? For(string folder) => (root, rules);
    }

    [Fact]
    public void DestinationOnlyPushesHeadToThatBranch()
    {
        Assert.Equal(["push", "origin", "HEAD:refs/heads/wip"], SourceControlService.BuildArguments("push", null, null, null, "wip"));
    }

    [Fact]
    public void SourceColonDestinationPushesThatSource()
    {
        Assert.Equal(["push", "origin", "feat/x:refs/heads/wip"], SourceControlService.BuildArguments("push", null, null, null, "feat/x:wip"));
    }

    [Fact]
    public void PushRefAndBranchTogetherAreRefused()
    {
        Assert.Throws<ArgumentException>(() => SourceControlService.BuildArguments("push", null, null, "feat/x", "wip"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-force")]
    [InlineData("a b")]
    [InlineData("a:b:c")]
    [InlineData("x..y")]
    public void InvalidDestinationIsRefusedAtPlanTime(string pushRef)
    {
        Assert.Throws<ArgumentException>(() => SourceControlService.BuildArguments("push", null, null, null, pushRef));
    }

    [Fact]
    public async Task ProtectedDestinationIsRefusedByRules()
    {
        var rules = new EffectiveRules(RepoRules.Empty with { ProtectedBranches = ["wip"] }, null);
        var runner = new Runner();
        var service = new SourceControlService(runner, new Source(_root, rules));

        await Assert.ThrowsAsync<RuleRefusedException>(() => service.PlanAsync(_root, "push", pushRef: "wip"));
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("push", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PlannedPushRefCarriesDestinationAsItsBranch()
    {
        var service = new SourceControlService(new Runner());

        var planned = await service.PlanAsync(_root, "push", pushRef: "wip");

        Assert.Equal("wip", planned.Branch);
        Assert.Equal("git push origin HEAD:refs/heads/wip", planned.Description);
    }

    [Fact]
    public async Task APlannedTokenIsDescribedByItsCommandAndAnUnknownTokenIsNot()
    {
        var service = new SourceControlService(new Runner());

        var planned = await service.PlanAsync(_root, "push", pushRef: "wip");

        Assert.Equal("git push origin HEAD:refs/heads/wip", service.Describe(planned.Token));
        Assert.Null(service.Describe("nope"));
    }

    [Fact]
    public async Task PlannedDeleteOfARemoteBranchIsDestructive()
    {
        var service = new SourceControlService(new Runner());

        var planned = await service.PlanAsync(_root, "push", pushRef: ":feat/x");

        Assert.Equal("git push origin :refs/heads/feat/x", planned.Description);
        Assert.True(service.IsDestructive(planned.Token));
    }

    // Answers merge-base --is-ancestor from a fixed set of merged remote refs; every other command succeeds.
    private sealed class RemoteRunner(params string[] merged) : IGitRunner
    {
        public HashSet<string> Merged { get; } = [.. merged];
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add(string.Join(' ', arguments));
            GitResult result = arguments is ["merge-base", "--is-ancestor", var ancestor, _]
                ? new GitResult(Merged.Contains(ancestor), Merged.Contains(ancestor) ? 0 : 1, string.Empty)
                : arguments[0] == "status" ? new GitResult(true, 0, string.Empty)
                : new GitResult(true, 0, "aaa\n");
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task BatchRemoteDeleteIsOneDestructiveSequenceOfPushDeletes()
    {
        var runner = new RemoteRunner("refs/remotes/origin/a", "refs/remotes/origin/b");
        var service = new SourceControlService(runner);

        var sequence = await service.PlanRemoteDeletesAsync(_root, ["a", "b"], "wip");

        Assert.Equal(2, sequence.Steps.Count);
        Assert.Equal(["push", "origin", ":refs/heads/a"], sequence.Steps[0].Arguments);
        Assert.Equal(["push", "origin", ":refs/heads/b"], sequence.Steps[1].Arguments);
        Assert.True(service.IsDestructive(sequence.Token));
        Assert.Contains("merge-base --is-ancestor refs/remotes/origin/b wip", runner.Calls);
    }

    [Fact]
    public async Task BatchRemoteDeleteRefusesWhenOneBranchIsNotMergedAndPlansNothing()
    {
        var runner = new RemoteRunner("refs/remotes/origin/a");
        var service = new SourceControlService(runner);

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanRemoteDeletesAsync(_root, ["a", "b"], "wip"));
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("push", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BatchRemoteDeleteNeedsBranchesAndMergedInto()
    {
        var service = new SourceControlService(new RemoteRunner());

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanRemoteDeletesAsync(_root, [], "wip"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanRemoteDeletesAsync(_root, ["a"], null));
    }

    [Fact]
    public async Task ResetKeepToARefIsPlannedAsADestructiveStep()
    {
        var service = new SourceControlService(new RemoteRunner());

        var planned = await service.PlanAsync(_root, "reset", branch: "ORIG_HEAD");

        Assert.Equal(["reset", "--keep", "ORIG_HEAD"], planned.Arguments);
        Assert.True(service.IsDestructive(planned.Token));
    }

    [Fact]
    public async Task ResetWithoutAValidRefIsRefused()
    {
        var service = new SourceControlService(new RemoteRunner());

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_root, "reset"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_root, "reset", branch: "-hard"));
    }

    [Fact]
    public async Task BatchRemoteDeleteRefusesAtConfirmWhenAnyBranchStopsBeingMergedAndRunsNothing()
    {
        var runner = new RemoteRunner("refs/remotes/origin/a", "refs/remotes/origin/b");
        var service = new SourceControlService(runner);
        var sequence = await service.PlanRemoteDeletesAsync(_root, ["a", "b"], "wip");

        runner.Merged.Remove("refs/remotes/origin/b");
        var result = await service.ConfirmAsync(sequence.Token);

        Assert.False(result.Ok);
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("push", StringComparison.Ordinal));
    }
}

