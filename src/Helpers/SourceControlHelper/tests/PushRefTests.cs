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

    // One submodule at a commit on a branch, with one uncommitted file and one commit not on any remote.
    private sealed class SubmoduleRunner : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            GitResult result = arguments is ["submodule", "status", "--recursive"]
                ? new GitResult(true, 0, " c264a86f1367 external/ProcessHelpers (heads/fix-x)\n")
                : arguments is ["rev-parse", "--abbrev-ref", "HEAD"] ? new GitResult(true, 0, "fix/x\n")
                : arguments is ["status", "--porcelain"] ? new GitResult(true, 0, " M a.txt\n")
                : arguments is ["log", "--branches", "--not", "--remotes", "--oneline"] ? new GitResult(true, 0, "c264a86 unpushed\n")
                : new GitResult(true, 0, string.Empty);
            return Task.FromResult(result);
        }
    }

    // The superproject reports the submodule as modified only when its untracked content is counted.
    private sealed class UntrackedInSubmoduleRunner : IGitRunner
    {
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            var line = string.Join(' ', arguments);
            Calls.Add(line);
            GitResult result = arguments[0] == "status"
                ? new GitResult(true, 0, line.Contains("--ignore-submodules=untracked") ? string.Empty : " M external/ProcessHelpers\n")
                : arguments is ["rev-parse", "--abbrev-ref", "HEAD"] ? new GitResult(true, 0, "feat/x\n")
                : new GitResult(true, 0, string.Empty);
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task SubmoduleStatusReportsCommitBranchDirtyAndUnpushed()
    {
        var service = new SourceControlService(new SubmoduleRunner());

        var sub = Assert.Single(await service.SubmoduleStatusAsync(_root));

        Assert.Equal("external/ProcessHelpers", sub.Path);
        Assert.Equal("c264a86f1367", sub.Commit);
        Assert.Equal("fix/x", sub.Branch);
        Assert.True(sub.Dirty);
        Assert.Equal(1, sub.Unpushed);
    }

    [Fact]
    public async Task PushIgnoresUntrackedContentInsideASubmodule()
    {
        var runner = new UntrackedInSubmoduleRunner();
        var service = new SourceControlService(runner);

        var planned = await service.PlanAsync(_root, "push");

        Assert.Equal(["push"], planned.Arguments);
        Assert.Contains("status --porcelain --ignore-submodules=untracked", runner.Calls);
    }

    // Answers a submodule listing with the given line, and records the folder each rev-parse ran in.
    private sealed class ListingRunner(string listed) : IGitRunner
    {
        public List<string> RevParseDirs { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            GitResult result;
            if (arguments is ["submodule", "status", "--recursive"])
            {
                result = new GitResult(true, 0, listed);
            }
            else if (arguments is ["rev-parse", "--abbrev-ref", "HEAD"])
            {
                RevParseDirs.Add(workingDirectory);
                result = new GitResult(true, 0, "fix/x\n");
            }
            else
            {
                result = new GitResult(true, 0, string.Empty);
            }

            return Task.FromResult(result);
        }
    }

    // A tracked change to the submodule's commit pointer stays visible with --ignore-submodules=untracked.
    private sealed class TrackedChangeRunner : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(arguments[0] == "status" ? new GitResult(true, 0, " M external/ProcessHelpers\n") : new GitResult(true, 0, string.Empty));
    }

    [Theory]
    [InlineData(" c264a86f1367 external/ProcessHelpers (heads/fix-x)", "external/ProcessHelpers")]
    [InlineData("+c264a86f1367 external/ProcessHelpers (heads/fix-x)", "external/ProcessHelpers")]
    [InlineData("Uc264a86f1367 external/ProcessHelpers (heads/fix-x)", "external/ProcessHelpers")]
    [InlineData(" c264a86f1367 my lib (heads/fix-x)", "my lib")]
    [InlineData(" c264a86f1367 my lib", "my lib")]
    public async Task SubmoduleStatusParsesEveryStateAndAPathWithSpaces(string line, string path)
    {
        var sub = Assert.Single(await new SourceControlService(new ListingRunner(line + "\n")).SubmoduleStatusAsync(_root));

        Assert.Equal(path, sub.Path);
        Assert.Equal("c264a86f1367", sub.Commit);
    }

    [Fact]
    public async Task UninitializedSubmoduleIsListedWithoutRunningGitInside()
    {
        var runner = new ListingRunner("-c264a86f1367 external/old\n");

        var sub = Assert.Single(await new SourceControlService(runner).SubmoduleStatusAsync(_root));

        Assert.Equal("external/old", sub.Path);
        Assert.Null(sub.Branch);
        Assert.Empty(runner.RevParseDirs);
    }

    [Fact]
    public async Task SubmoduleGitChecksRunInsideTheSubmoduleFolder()
    {
        var runner = new ListingRunner(" c264a86f1367 external/ProcessHelpers (heads/fix-x)\n");

        await new SourceControlService(runner).SubmoduleStatusAsync(_root);

        Assert.Equal([Path.Combine(_root, "external/ProcessHelpers")], runner.RevParseDirs);
    }

    [Fact]
    public async Task PushStillRefusesAModifiedSubmoduleCommitPointer()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => new SourceControlService(new TrackedChangeRunner()).PlanAsync(_root, "push"));
    }

    // The submodule's HEAD is read from its own folder; changing it between plan and confirm must refuse the sequence.
    private sealed class MovingHeadRunner : IGitRunner
    {
        public string SubmoduleHead { get; set; } = "sub1";
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add(string.Join(' ', arguments));
            GitResult result = arguments is ["rev-parse", "HEAD"] && workingDirectory.EndsWith("ProcessHelpers", StringComparison.Ordinal)
                ? new GitResult(true, 0, SubmoduleHead + "\n")
                : new GitResult(true, 0, "aaa\n");
            return Task.FromResult(result);
        }
    }

    [Fact]
    public void RuleGuardRefusesAnActionOutsideTheWriteListWithNoRuleCase()
    {
        var rules = new EffectiveRules(RepoRules.Empty, null);

        Assert.NotNull(RuleGuard.Check(rules, "some_new_action", "wip", null));
    }

    [Fact]
    public async Task SubmodulePushToAProtectedBranchIsRefusedByTheSuperprojectRules()
    {
        var rules = new EffectiveRules(RepoRules.Empty with { ProtectedBranches = ["wip"] }, null);
        var runner = new Runner();
        var service = new SourceControlService(runner, new Source(_root, rules));

        await Assert.ThrowsAsync<RuleRefusedException>(() => service.PlanSubmodulePushAsync(_root, "external/ProcessHelpers", "wip", "update pointer"));
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("push", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SubmodulePushSequenceRunsThePushInTheSubmoduleThenStagesAndCommitsThePointer()
    {
        var service = new SourceControlService(new Runner());

        var sequence = await service.PlanSubmodulePushAsync(_root, "external/ProcessHelpers", "feat/x", "update pointer");

        Assert.Equal(3, sequence.Steps.Count);
        Assert.Equal(Path.Combine(_root, "external/ProcessHelpers"), sequence.Steps[0].RepoPath);
        Assert.Equal(["push", "origin", "feat/x"], sequence.Steps[0].Arguments);
        Assert.Equal(_root, sequence.Steps[1].RepoPath);
        Assert.Equal(["add", "--", "external/ProcessHelpers"], sequence.Steps[1].Arguments);
        Assert.Equal(["commit", "-m", "update pointer"], sequence.Steps[2].Arguments);
    }

    [Fact]
    public async Task SubmoduleHeadMovedBetweenPlanAndConfirmRefusesTheWholeSequence()
    {
        var runner = new MovingHeadRunner();
        var service = new SourceControlService(runner);
        var sequence = await service.PlanSubmodulePushAsync(_root, "external/ProcessHelpers", "feat/x", "update pointer");

        runner.SubmoduleHead = "sub2";
        var result = await service.ConfirmAsync(sequence.Token);

        Assert.False(result.Ok);
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("push", StringComparison.Ordinal));
    }

    // Fakes the release check: ls-remote lists origin's tags (or fails); the branches containing the tag's commit are listed by --contains.
    private sealed class ReleaseRunner(bool lsOk, string remoteLines, string containing) : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            GitResult result = arguments is ["ls-remote", "--tags", "origin"] ? (lsOk ? new GitResult(true, 0, remoteLines) : new GitResult(false, 128, string.Empty))
                : arguments is ["branch", "-r", "--contains", _] ? new GitResult(true, 0, containing)
                : new GitResult(true, 0, string.Empty);
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task ReleaseIsNotReadyWhenTheTagIsMissingOnOrigin()
    {
        var service = new SourceControlService(new ReleaseRunner(true, "abc\trefs/tags/v9.9.9\n", "origin/wip\n"));

        var check = await service.ReleaseReadyAsync(_root, "v1.0.20");

        Assert.False(check.TagOnOrigin);
        Assert.False(check.Ready);
    }

    [Fact]
    public async Task ReleaseIsUnknownWhenOriginCannotBeRead()
    {
        var service = new SourceControlService(new ReleaseRunner(false, string.Empty, string.Empty));

        var check = await service.ReleaseReadyAsync(_root, "v1.0.20");

        Assert.Null(check.TagOnOrigin);
        Assert.Null(check.Ready);
    }

    [Fact]
    public async Task ReleaseIsReadyWhenTheTagAndItsCommitAreOnOrigin()
    {
        var service = new SourceControlService(new ReleaseRunner(true, "abc123\trefs/tags/v1.0.20^{}\n", "  origin/wip\n"));

        var check = await service.ReleaseReadyAsync(_root, "v1.0.20");

        Assert.True(check.Ready);
    }

    [Fact]
    public void WorkflowRunPassesEachInputAsARawField()
    {
        var args = GhWriteCatalog.Build(new GhWriteRequest("workflow", "run", Name: "release-package.yml", Ref: "wip", Inputs: new Dictionary<string, string> { ["tag"] = "v1.0.20" }));

        Assert.Contains("--raw-field=tag=v1.0.20", args);
    }

    [Fact]
    public void WorkflowInputWithABadKeyIsRefused()
    {
        Assert.Throws<ArgumentException>(() => GhWriteCatalog.Build(new GhWriteRequest("workflow", "run", Name: "release-package.yml", Inputs: new Dictionary<string, string> { ["bad key;"] = "x" })));
    }

    [Fact]
    public void WorkflowInputWithAnEmptyValueIsRefused()
    {
        Assert.Throws<ArgumentException>(() => GhWriteCatalog.Build(new GhWriteRequest("workflow", "run", Name: "release-package.yml", Inputs: new Dictionary<string, string> { ["tag"] = " " })));
    }

    [Fact]
    public void ATagInputGatesAtHigh()
    {
        var args = GhWriteCatalog.Build(new GhWriteRequest("workflow", "run", Name: "release-package.yml", Inputs: new Dictionary<string, string> { ["tag"] = "v1.0.20" }));

        Assert.True(GhWriteCatalog.GatesAtHigh(args));
        Assert.False(GhWriteCatalog.GatesAtHigh(GhWriteCatalog.Build(new GhWriteRequest("workflow", "run", Name: "release-package.yml", Inputs: new Dictionary<string, string> { ["note"] = "x" }))));
    }

    // Fakes tag reads: ls-remote lists origin's tags (or fails), the local tag may or may not exist, and rev resolves to a commit.
    private sealed class TagRunner(bool lsOk, string remoteLines, string? localTagCommit, string revCommit) : IGitRunner
    {
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add(string.Join(' ', arguments));
            GitResult result = arguments is ["ls-remote", "--tags", "origin"] ? (lsOk ? new GitResult(true, 0, remoteLines) : new GitResult(false, 128, string.Empty))
                : arguments is ["rev-parse", "-q", "--verify", "refs/tags/v1.0.20^{commit}"] ? (localTagCommit is null ? new GitResult(false, 1, string.Empty) : new GitResult(true, 0, localTagCommit + "\n"))
                : arguments is ["rev-parse", "--verify", "-q", "HEAD^{commit}"] || arguments[0] == "rev-parse" && arguments.Count == 3 && arguments[2] == "HEAD^{commit}" ? new GitResult(true, 0, revCommit + "\n")
                : arguments[0] == "rev-parse" && arguments.Count == 3 && arguments[1] == "--verify" ? new GitResult(true, 0, revCommit + "\n")
                : new GitResult(true, 0, string.Empty);
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task TagRefusesANameThatIsNotAVersion()
    {
        var service = new SourceControlService(new TagRunner(true, string.Empty, null, "abc"));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanTagAsync(_root, "release-1", "HEAD", "release"));
    }

    [Fact]
    public async Task TagRefusesAVersionAlreadyOnOrigin()
    {
        var service = new SourceControlService(new TagRunner(true, "abc\trefs/tags/v1.0.20\n", null, "abc"));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanTagAsync(_root, "v1.0.20", "HEAD", "release"));
    }

    [Fact]
    public async Task TagRefusesWhenOriginCannotBeReadAsUnknownNotMissing()
    {
        var service = new SourceControlService(new TagRunner(false, string.Empty, null, "abc"));

        var ex = await Assert.ThrowsAsync<ArgumentException>(() => service.PlanTagAsync(_root, "v1.0.20", "HEAD", "release"));
        Assert.Contains("could not", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TagPlansAnAnnotatedTagAtTheCommit()
    {
        var service = new SourceControlService(new TagRunner(true, string.Empty, null, "abc123"));

        var planned = await service.PlanTagAsync(_root, "v1.0.20", "HEAD", "release");

        Assert.Equal("tag", planned.Action);
        Assert.Equal(["tag", "-a", "v1.0.20", "-m", "release", "abc123"], planned.Arguments);
    }

    [Fact]
    public async Task PushTagIsPlannedAsHighWithAnExplicitRefspec()
    {
        var service = new SourceControlService(new TagRunner(true, string.Empty, "abc123", "abc123"));

        var planned = await service.PlanPushTagAsync(_root, "v1.0.20");

        Assert.Equal(["push", "origin", "refs/tags/v1.0.20:refs/tags/v1.0.20"], planned.Arguments);
        Assert.True(service.IsDestructive(planned.Token));
    }

    [Fact]
    public async Task PushTagRefusesAMovedTag()
    {
        var service = new SourceControlService(new TagRunner(true, "old999\trefs/tags/v1.0.20^{}\n", "abc123", "abc123"));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanPushTagAsync(_root, "v1.0.20"));
    }

    // Fakes the origin check before the pointer commit: fetch can fail, and the pointer commit can be missing from origin.
    private sealed class OriginCheckRunner(bool fetchOk, int ancestorExit) : IGitRunner
    {
        public List<string> Calls { get; } = [];

        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            var line = string.Join(' ', arguments);
            Calls.Add(line);
            GitResult result = arguments[0] switch
            {
                "fetch" => new GitResult(fetchOk, fetchOk ? 0 : 128, string.Empty),
                "merge-base" => new GitResult(ancestorExit == 0, ancestorExit, string.Empty),
                "rev-parse" when arguments.Count == 2 => new GitResult(true, 0, "sub1\n"),
                "rev-parse" => new GitResult(true, 0, "feat/x\n"),
                _ => new GitResult(true, 0, string.Empty),
            };
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task SubmodulePointerNotOnOriginStopsBeforeThePointerCommit()
    {
        var runner = new OriginCheckRunner(fetchOk: true, ancestorExit: 1);
        var service = new SourceControlService(runner);
        var sequence = await service.PlanSubmodulePushAsync(_root, "external/ProcessHelpers", "feat/x", "update pointer");

        var result = await service.ConfirmAsync(sequence.Token);

        Assert.False(result.Ok);
        Assert.Contains("merge-base --is-ancestor sub1 refs/remotes/origin/feat/x", runner.Calls);
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("commit", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SubmoduleFetchFailureIsReportedAsCouldNotVerifyNotAsUnpushed()
    {
        var runner = new OriginCheckRunner(fetchOk: false, ancestorExit: 1);
        var service = new SourceControlService(runner);
        var sequence = await service.PlanSubmodulePushAsync(_root, "external/ProcessHelpers", "feat/x", "update pointer");

        var result = await service.ConfirmAsync(sequence.Token);

        Assert.False(result.Ok);
        Assert.Contains("Could not verify", result.Output);
        Assert.DoesNotContain(runner.Calls, c => c.StartsWith("commit", StringComparison.Ordinal));
    }

    // Answers the current branch and how many commits the branch is ahead of its upstream; a clean tree otherwise.
    private sealed class StateRunner(string head, string aheadCount) : IGitRunner
    {
        public Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            GitResult result = arguments is ["rev-parse", "--abbrev-ref", "HEAD"] ? new GitResult(true, 0, head + "\n")
                : arguments is ["rev-list", "--count", "@{u}..HEAD"] ? new GitResult(true, 0, aheadCount + "\n")
                : arguments[0] == "status" ? new GitResult(true, 0, string.Empty)
                : new GitResult(true, 0, "aaa\n");
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task PushWithNothingNewIsRefusedAtPlan()
    {
        var service = new SourceControlService(new StateRunner("feat/x", "0"));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_root, "push"));
    }

    [Fact]
    public async Task PushFromADetachedHeadIsRefusedAtPlan()
    {
        var service = new SourceControlService(new StateRunner("HEAD", "2"));

        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAsync(_root, "push"));
    }

    [Fact]
    public async Task PushWithSomethingNewIsPlanned()
    {
        var planned = await new SourceControlService(new StateRunner("feat/x", "2")).PlanAsync(_root, "push");

        Assert.Equal(["push"], planned.Arguments);
    }

    [Fact]
    public async Task SequenceMergeUsesMergeRefAndNotTheSequenceBranch()
    {
        var sequence = await new SourceControlService(new Runner()).PlanSequenceAsync(_root, ["merge", "push"], branch: "wip", mergeRef: "feat/x");

        Assert.Contains("feat/x", sequence.Steps[0].Arguments);
        Assert.DoesNotContain("wip", sequence.Steps[0].Arguments);
    }

    [Fact]
    public async Task SequenceMergeWithoutMergeRefIsRefused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => new SourceControlService(new Runner()).PlanSequenceAsync(_root, ["merge", "push"], branch: "wip"));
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

