using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class GateVerifyTests
{
    private sealed class CountingRunner : IGateRunner
    {
        public List<string> Ran { get; } = [];

        public Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
        {
            Ran.Add(step.Name);
            return Task.FromResult((0, string.Empty));
        }
    }

    private sealed class FixedUpdater(PackageApplyResult result, params string[] ids) : IPackageUpdater
    {
        public Task<IReadOnlyList<string>> PlanAsync(GateStep step, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(ids);

        public Task<PackageApply> ApplyAsync(GateStep step, string packageId, CancellationToken ct = default) => Task.FromResult(new PackageApply(result));

        public Task<IReadOnlyList<string>> RestoreAsync(GateStep step, string packageId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class NoopCommitter : ICommitter
    {
        public Task<bool> IsPendingAsync(string repo, CancellationToken ct = default) => Task.FromResult(false);

        public Task<IReadOnlyList<CommitResult>> CommitLiteAsync(string root, IReadOnlyList<string> skipPaths, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CommitResult>>([]);

        public Task<string> CommitPackageAsync(GateStep step, string packageId, PackageApply change, CancellationToken ct = default) => Task.FromResult("sha");

        public Task<string> HeadAsync(string repo, CancellationToken ct = default) => Task.FromResult("sha");

        public Task<string?> RevertAsync(string repo, string sha, CancellationToken ct = default) => Task.FromResult<string?>(null);

        public Task<string?> BlockedAsync(string repo, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private sealed class FixedToolRunner(string reply) : IGateToolRunner
    {
        public List<string> Folders { get; } = [];

        public Task<string> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
        {
            Folders.Add(workingDirectory);
            return Task.FromResult(reply);
        }
    }

    [Theory]
    [InlineData("lint_check", "{\"ok\":false}", false)]
    [InlineData("lint_check", "{\"ok\":true,\"findings\":[{\"Severity\":\"error\"}]}", false)]
    [InlineData("lint_check", "{\"ok\":true,\"findings\":[{\"Severity\":\"warning\"}]}", true)]
    [InlineData("project_audit", "{\"ok\":true,\"findings\":[{\"severity\":\"error\"}]}", false)]
    [InlineData("resx_check", "{\"ok\":true,\"findings\":[{\"Kind\":\"missing\"}]}", false)]
    [InlineData("resx_check", "{\"ok\":true,\"findings\":[{\"Kind\":\"unused\"}]}", true)]
    [InlineData("localization_sync_check", "{\"ok\":true,\"findings\":[{\"kind\":\"placeholder-mismatch\"}]}", false)]
    [InlineData("localization_sync_check", "{\"ok\":true,\"findings\":[{\"kind\":\"missing\"}]}", false)]
    [InlineData("localization_sync_check", "{\"ok\":true,\"findings\":[{\"kind\":\"extra\"}]}", true)]
    [InlineData("string_scan", "{\"ok\":true,\"findings\":[{\"Literal\":\"x\"}]}", true)]
    [InlineData("run_tests", "{\"ok\":true,\"passed\":false}", false)]
    [InlineData("run_tests", "{\"ok\":true,\"summary\":{\"failed\":1}}", false)]
    [InlineData("run_tests", "{\"ok\":true,\"summary\":{\"failed\":0}}", true)]
    [InlineData("test_affected", "{\"ok\":true,\"count\":3}", true)]
    [InlineData("test_affected", "{\"ok\":false}", false)]
    [InlineData("lint_check", "not json", false)]
    public async Task AToolStepPassesOrFailsByItsReply(string tool, string reply, bool passes)
    {
        var step = new GateStep(tool, tool, [], Kind: GateStepKind.Tool, WorkingDirectory: "sub");
        var toolRunner = new FixedToolRunner(reply);

        var results = await GateRunner.RunAsync([step], ".", new CountingRunner(), toolRunner: toolRunner);

        Assert.Equal(passes, results[0].Passed);
        Assert.Equal(["sub"], toolRunner.Folders);
    }

    [Fact]
    public async Task OneQuotedCommandTextFeedsThePropertyAndTheResult()
    {
        var step = new GateStep("build", @"C:\Program Files\MSBuild.exe", ["-m:1", @"a b\App.csproj"]);

        var results = await GateRunner.RunAsync([step], ".", new CountingRunner());

        const string Expected = "\"C:\\Program Files\\MSBuild.exe\" -m:1 \"a b\\App.csproj\"";
        Assert.Equal(Expected, step.CommandText);
        Assert.Equal(Expected, results[0].Command);
    }

    private sealed class ScriptedUpdater(List<string> log, string[] ids) : IPackageUpdater
    {
        public string? Fails { get; init; }

        public string? Throws { get; init; }

        public string? Cancels { get; init; }

        public bool RestoreThrows { get; init; }

        public Task<IReadOnlyList<string>> PlanAsync(GateStep step, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(ids);

        public Task<PackageApply> ApplyAsync(GateStep step, string packageId, CancellationToken ct = default)
        {
            log.Add("apply " + packageId);
            if (packageId == Cancels)
            {
                throw new OperationCanceledException();
            }

            if (packageId == Throws)
            {
                throw new IOException("boom");
            }

            return Task.FromResult(new PackageApply(packageId == Fails ? PackageApplyResult.Failed : PackageApplyResult.Applied));
        }

        public Task<IReadOnlyList<string>> RestoreAsync(GateStep step, string packageId, CancellationToken ct = default)
        {
            log.Add("restore " + packageId);
            return RestoreThrows ? throw new IOException("locked") : Task.FromResult<IReadOnlyList<string>>(["src/App.csproj"]);
        }
    }

    private sealed class ScriptedCommitter(List<string> log) : ICommitter
    {
        private int _head;

        public string? Throws { get; init; }

        public bool HeadMovesBeforeThrow { get; init; }

        public string? Cancels { get; init; }

        public string? Blocked { get; init; }

        public bool HeadUnreadableAfterThrow { get; init; }

        private bool _unreadable;

        public Task<string?> BlockedAsync(string repo, CancellationToken ct = default) => Task.FromResult(Blocked);

        public Task<bool> IsPendingAsync(string repo, CancellationToken ct = default) => Task.FromResult(false);

        public Task<IReadOnlyList<CommitResult>> CommitLiteAsync(string root, IReadOnlyList<string> skipPaths, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CommitResult>>([]);

        public Task<string> CommitPackageAsync(GateStep step, string packageId, PackageApply change, CancellationToken ct = default)
        {
            log.Add("commit " + packageId);
            if (packageId == Cancels)
            {
                throw new OperationCanceledException();
            }

            if (packageId == Throws)
            {
                _head += HeadMovesBeforeThrow ? 1 : 0;
                _unreadable = HeadUnreadableAfterThrow;
                throw new IOException("hook");
            }

            _head++;
            return Task.FromResult("sha" + _head);
        }

        public Task<string> HeadAsync(string repo, CancellationToken ct = default) =>
            _unreadable ? throw new IOException("no head") : Task.FromResult("sha" + _head);

        public string? RevertError { get; init; }

        public Action? OnRevert { get; init; }

        public Task<string?> RevertAsync(string repo, string sha, CancellationToken ct = default)
        {
            log.Add("revert " + sha);
            OnRevert?.Invoke();
            return Task.FromResult(RevertError);
        }
    }

    // Fails every test run until the log holds the wanted number of reverts.
    private sealed class RedRunner(List<string> log, int greenAfter) : IGateRunner
    {
        public bool Throws { get; init; }

        public Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
        {
            log.Add("run " + step.Name);
            var verify = step.Arguments.Contains("test");
            if (verify && Throws)
            {
                throw new InvalidOperationException("could not start");
            }

            var reverts = log.Count(l => l.StartsWith("revert ", StringComparison.Ordinal));
            return Task.FromResult((verify && reverts < greenAfter ? 1 : 0, string.Empty));
        }
    }

    private static async Task<(IReadOnlyList<GateStepResult> Results, List<string> Log)> Red(
        int greenAfter,
        Func<List<string>, ScriptedCommitter>? committer = null,
        bool throws = false,
        CancellationToken ct = default,
        Func<List<string>, IPackageUpdater>? updater = null)
    {
        var log = new List<string>();
        var results = await GateRunner.RunAsync(
            [new GateStep("pre", "dotnet", ["build"]), Update(), Verify()],
            ".",
            new RedRunner(log, greenAfter) { Throws = throws },
            ct,
            updater?.Invoke(log) ?? new ScriptedUpdater(log, ["A", "B"]),
            committer?.Invoke(log) ?? new ScriptedCommitter(log),
            applied => [new GateStep("verify", "dotnet", ["test"])]);
        return (results, log);
    }

    private static string Text(IReadOnlyList<GateStepResult> results) => string.Join("\n", results.Select(r => r.Name + " " + r.Output));

    [Fact]
    public async Task ARedCheckRevertsTheNewestPackagesUntilGreen()
    {
        var (results, log) = await Red(greenAfter: 2);

        Assert.Equal(["run pre", "apply A", "commit A", "apply B", "commit B", "run verify", "run verify", "revert sha2", "run pre", "run verify", "run verify", "revert sha1", "run pre", "run verify"], log);
        Assert.Contains(results, r => !r.Passed && !r.Skipped);
        Assert.Contains("sha2", Text(results), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGreenCheckRevertsNothing()
    {
        var (_, log) = await Red(greenAfter: 0);

        Assert.DoesNotContain(log, l => l.StartsWith("revert", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StillRedAfterEveryRevertIsNotBlamedOnThePackages()
    {
        var (results, log) = await Red(greenAfter: 9);

        Assert.Equal(2, log.Count(l => l.StartsWith("revert", StringComparison.Ordinal)));
        Assert.Contains("not attributed", Text(results), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailedRevertStopsAndListsWhatIsLeft()
    {
        var (results, log) = await Red(greenAfter: 9, l => new ScriptedCommitter(l) { RevertError = "conflict in x" });

        Assert.Single(log, l => l.StartsWith("revert", StringComparison.Ordinal));
        Assert.Contains("conflict in x", Text(results), StringComparison.Ordinal);
        Assert.Contains("git revert --no-edit sha1", Text(results), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACancelDuringARevertStopsAndListsWhatIsLeft()
    {
        using var cancel = new CancellationTokenSource();

        var (results, log) = await Red(greenAfter: 9, l => new ScriptedCommitter(l) { OnRevert = cancel.Cancel }, ct: cancel.Token);

        Assert.Single(log, l => l.StartsWith("revert", StringComparison.Ordinal));
        Assert.Equal("revert sha2", log[^1]);
        Assert.Contains("git revert --no-edit sha1", Text(results), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunnerThatThrowsKeepsTheCommitsAndRevertsNothing()
    {
        var (results, log) = await Red(greenAfter: 9, throws: true);

        Assert.DoesNotContain(log, l => l.StartsWith("revert", StringComparison.Ordinal));
        Assert.Contains("could not start", Text(results), StringComparison.Ordinal);
        Assert.Contains("git revert --no-edit sha1", Text(results), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAbortRevertsNothing()
    {
        var (_, log) = await Red(greenAfter: 9, updater: l => new ScriptedUpdater(l, ["A", "B"]) { Fails = "B", RestoreThrows = true });

        Assert.DoesNotContain(log, l => l.StartsWith("revert", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARedReRunAfterAFailedApplyRevertsTheCommittedPackage()
    {
        var (_, log) = await Red(greenAfter: 1, updater: l => new ScriptedUpdater(l, ["A", "B"]) { Fails = "B" });

        Assert.Equal(["run pre", "apply A", "commit A", "apply B", "restore B", "run pre", "run verify", "run verify", "revert sha1", "run pre", "run verify"], log);
    }

    // Fails the first test run only, the way a half-written build output does.
    private sealed class FlakyRunner(List<string> log) : IGateRunner
    {
        private bool _failed;

        public Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
        {
            log.Add(string.Join(' ', step.Arguments));
            var fails = step.Arguments[0] == "test" && !_failed;
            _failed |= fails;
            return Task.FromResult((fails ? 1 : 0, string.Empty));
        }
    }

    [Fact]
    public async Task ACheckThatPassesOnARebuildRevertsNothing()
    {
        var log = new List<string>();

        var results = await GateRunner.RunAsync(
            [Update(), Verify()],
            ".",
            new FlakyRunner(log),
            updater: new ScriptedUpdater(log, ["A"]),
            committer: new ScriptedCommitter(log),
            expandVerify: _ => [new GateStep("verify", "dotnet", ["test", "-c", "Debug", "--filter", "x", "t/App.Tests.csproj"])]);

        Assert.Equal(
            ["apply A", "commit A", "test -c Debug --filter x t/App.Tests.csproj", "build -c Debug --no-incremental -m:1 t/App.Tests.csproj", "test -c Debug --filter x t/App.Tests.csproj"],
            log);
        Assert.All(results, r => Assert.True(r.Passed));
    }

    private sealed class LoggingRunner(List<string> log) : IGateRunner
    {
        public Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
        {
            log.Add("run " + step.Name);
            return Task.FromResult((0, string.Empty));
        }
    }

    private static async Task<(IReadOnlyList<GateStepResult> Results, List<string> Log)> Lite(
        Func<List<string>, IPackageUpdater> updater,
        Func<List<string>, ICommitter>? committer = null)
    {
        var log = new List<string>();
        var results = await GateRunner.RunAsync(
            [new GateStep("pre", "dotnet", ["build"]), Update(), Verify()],
            ".",
            new LoggingRunner(log),
            updater: updater(log),
            committer: committer?.Invoke(log) ?? new ScriptedCommitter(log),
            expandVerify: applied => [new GateStep("verify " + string.Join("+", applied.Select(a => a.Id)), "dotnet", ["test"])]);
        return (results, log);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedOrThrowingApplyIsRestoredAndTheCommittedPackagesAreCheckedAgain(bool throws)
    {
        var (results, log) = await Lite(l => new ScriptedUpdater(l, ["A", "B", "C"]) { Fails = throws ? null : "B", Throws = throws ? "B" : null });

        Assert.Equal(["run pre", "apply A", "commit A", "apply B", "restore B", "apply C", "commit C", "run pre", "run verify A+C"], log);
        Assert.False(results[1].Passed);
        Assert.Contains("git revert --no-edit sha1", results[1].Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARepoInTheMiddleOfAGitOperationAppliesNothing()
    {
        var (results, log) = await Lite(l => new ScriptedUpdater(l, ["A"]), l => new ScriptedCommitter(l) { Blocked = "merge in progress" });

        Assert.Equal(["run pre"], log);
        Assert.False(results[1].Passed);
        Assert.Contains("merge in progress", results[1].Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHeadThatCannotBeReadAfterAFailedCommitIsNotRestored()
    {
        var (results, log) = await Lite(l => new ScriptedUpdater(l, ["A", "B"]), l => new ScriptedCommitter(l) { Throws = "B", HeadUnreadableAfterThrow = true });

        Assert.DoesNotContain("restore B", log);
        Assert.Contains("git revert --no-edit sha1", results[1].Output, StringComparison.Ordinal);
        Assert.False(results[1].Passed);
    }

    [Fact]
    public async Task TheRestoredFilesAreListed()
    {
        var (results, _) = await Lite(l => new ScriptedUpdater(l, ["A"]) { Fails = "A" });

        Assert.Contains("src/App.csproj", results[1].Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASubmodulePackageCommitNamesThePinMove()
    {
        var log = new List<string>();
        var root = Path.GetFullPath(".");
        var step = Update() with { WorkingDirectory = Path.Combine(root, "external", "Plugins") };

        var results = await GateRunner.RunAsync([step], root, new LoggingRunner(log), updater: new ScriptedUpdater(log, ["A"]), committer: new ScriptedCommitter(log));

        Assert.Contains("git add external/Plugins", results[0].Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailureWithNothingAppliedChecksNothingAgain()
    {
        var (_, log) = await Lite(l => new ScriptedUpdater(l, ["A"]) { Fails = "A" });

        Assert.Equal(["run pre", "apply A", "restore A"], log);
    }

    [Fact]
    public async Task ACommitFailureThatLeftHeadAloneRestoresAndStops()
    {
        var (results, log) = await Lite(l => new ScriptedUpdater(l, ["A", "B", "C"]), l => new ScriptedCommitter(l) { Throws = "B" });

        Assert.Equal(["run pre", "apply A", "commit A", "apply B", "commit B", "restore B", "run pre", "run verify A"], log);
        Assert.False(results[1].Passed);
    }

    [Fact]
    public async Task ACommitFailureThatMovedHeadCountsAsAppliedAndGoesOn()
    {
        var (results, log) = await Lite(l => new ScriptedUpdater(l, ["A", "B"]), l => new ScriptedCommitter(l) { Throws = "A", HeadMovesBeforeThrow = true });

        Assert.Equal(["run pre", "apply A", "commit A", "apply B", "commit B", "run pre", "run verify A+B"], log);
        Assert.False(results[1].Passed);
    }

    [Fact]
    public async Task AFailedRestoreRunsNothingAgain()
    {
        var (results, log) = await Lite(l => new ScriptedUpdater(l, ["A", "B"]) { Fails = "B", RestoreThrows = true });

        Assert.Equal(["run pre", "apply A", "commit A", "apply B", "restore B"], log);
        Assert.False(results[1].Passed);
        Assert.True(results[2].Skipped);
    }

    private static GateStep SubUpdate() => Update() with { Name = "sub update", WorkingDirectory = "sub" };

    [Fact]
    public async Task AFailedApplyDoesNotStopLaterReposAndTheChecksRunAgainOnce()
    {
        var log = new List<string>();

        var results = await GateRunner.RunAsync(
            [new GateStep("pre", "dotnet", ["build"]), Update(), SubUpdate(), Verify()],
            ".",
            new LoggingRunner(log),
            updater: new ScriptedUpdater(log, ["A", "B"]) { Fails = "B" },
            committer: new ScriptedCommitter(log),
            expandVerify: _ => [new GateStep("verify", "dotnet", ["test"])]);

        Assert.Equal(["run pre", "apply A", "commit A", "apply B", "restore B", "apply A", "commit A", "apply B", "restore B", "run pre", "run verify"], log);
        Assert.False(results[1].Passed);
        Assert.False(results[2].Passed);
        Assert.False(results[2].Skipped);
    }

    [Fact]
    public async Task ACommitFailureStillStopsLaterRepos()
    {
        var log = new List<string>();

        var results = await GateRunner.RunAsync(
            [Update(), SubUpdate()],
            ".",
            new LoggingRunner(log),
            updater: new ScriptedUpdater(log, ["A", "B"]),
            committer: new ScriptedCommitter(log) { Throws = "B" });

        Assert.Equal(["apply A", "commit A", "apply B", "commit B", "restore B"], log);
        Assert.True(results[1].Skipped);
    }

    [Fact]
    public async Task InFullModeAFailureWithNothingAppliedRunsNoPlannedStep()
    {
        var log = new List<string>();

        var results = await GateRunner.RunAsync(
            [Update(), new GateStep("build", "dotnet", ["build"])],
            ".",
            new LoggingRunner(log),
            updater: new ScriptedUpdater(log, ["A"]) { Fails = "A" },
            committer: new ScriptedCommitter(log));

        Assert.Equal(["apply A", "restore A"], log);
        Assert.True(results[1].Skipped);
    }

    [Fact]
    public async Task ACancelDuringTheCommitRestoresOnceAndStops()
    {
        var (results, log) = await Lite(l => new ScriptedUpdater(l, ["A", "B"]), l => new ScriptedCommitter(l) { Cancels = "A" });

        Assert.Equal(["run pre", "apply A", "commit A", "restore A"], log);
        Assert.False(results[1].Passed);
        Assert.True(results[2].Skipped);
    }

    private sealed class CancellingPlanner : IPackageUpdater
    {
        public Task<IReadOnlyList<string>> PlanAsync(GateStep step, CancellationToken ct = default) => throw new OperationCanceledException();

        public Task<PackageApply> ApplyAsync(GateStep step, string packageId, CancellationToken ct = default) => throw new InvalidOperationException();

        public Task<IReadOnlyList<string>> RestoreAsync(GateStep step, string packageId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class CancellingRunner : IGateRunner
    {
        public Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default) =>
            throw new OperationCanceledException();
    }

    [Fact]
    public async Task ACancelInPlanningOrAStepStillReturnsResults()
    {
        var (planned, _) = await Lite(_ => new CancellingPlanner());
        var ran = await GateRunner.RunAsync([new GateStep("pre", "dotnet", ["build"]), Verify()], ".", new CancellingRunner());

        Assert.False(planned[1].Passed);
        Assert.False(ran[0].Passed);
        Assert.True(ran[1].Skipped);
    }

    [Fact]
    public async Task ACancelDuringApplyRestoresAndStops()
    {
        var (results, log) = await Lite(l => new ScriptedUpdater(l, ["A", "B", "C"]) { Cancels = "B" });

        Assert.Equal(["run pre", "apply A", "commit A", "apply B", "restore B"], log);
        Assert.False(results[1].Passed);
        Assert.True(results[2].Skipped);
    }

    private static GateStep Update() => new("dotnet package update", "dotnet", ["App.sln"], Kind: GateStepKind.PackageUpdate);

    private static GateStep Verify() => new("verify", "verify", [], Kind: GateStepKind.VerifyAfterUpdate);

    [Fact]
    public async Task NothingAppliedMeansTheVerifyStepRunsNothing()
    {
        var runner = new CountingRunner();

        var results = await GateRunner.RunAsync([Update(), Verify()], ".", runner, updater: new FixedUpdater(PackageApplyResult.Skipped, "Pkg.A"), committer: new NoopCommitter(), expandVerify: _ => [new GateStep("expanded", "dotnet", ["build"])]);

        Assert.Empty(runner.Ran);
        Assert.True(results[^1].Passed);
    }

    [Fact]
    public async Task AppliedPackageExpandsTheVerifyStepIntoItsCommands()
    {
        var runner = new CountingRunner();
        var seen = new List<string>();

        var results = await GateRunner.RunAsync(
            [Update(), Verify()],
            ".",
            runner,
            updater: new FixedUpdater(PackageApplyResult.Applied, "Pkg.A"),
            committer: new NoopCommitter(),
            expandVerify: applied =>
            {
                seen.AddRange(applied.Select(a => a.Id));
                return [new GateStep("expanded build", "dotnet", ["build"])];
            });

        Assert.Equal(["Pkg.A"], seen);
        Assert.Equal(["expanded build"], runner.Ran);
        Assert.All(results, r => Assert.True(r.Passed));
    }

    [Fact]
    public async Task AppliedPackageWithoutAnExpanderFailsTheVerifyStep()
    {
        var runner = new CountingRunner();

        var results = await GateRunner.RunAsync(
            [Update(), Verify()],
            ".",
            runner,
            updater: new FixedUpdater(PackageApplyResult.Applied, "Pkg.A"),
            committer: new NoopCommitter());

        Assert.False(results[^1].Passed);
        Assert.Empty(runner.Ran);
    }
}
