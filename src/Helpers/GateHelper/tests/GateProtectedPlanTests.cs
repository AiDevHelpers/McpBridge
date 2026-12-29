using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class GateProtectedPlanTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-protected-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Repo(string superHead, string subHead)
    {
        Write(".git/HEAD", superHead);
        Write(".gitmodules", "[submodule \"external/Plugins\"]\n\tpath = external/Plugins\n\turl = https://example.test/plugins.git\n");
        // A submodule's .git is a file that points at its git folder.
        Write("external/Plugins/.git", "gitdir: ../../.git/modules/Plugins\n");
        Write(".git/modules/Plugins/HEAD", subHead);
        Write("Root.sln", string.Empty);
        Write("external/Plugins/Plugins.sln", string.Empty);
    }

    private static string On(string branch) => "ref: refs/heads/" + branch + "\n";

    private const string Detached = "0123456789012345678901234567890123456789\n";

    private IReadOnlyList<GateStep> Updates(List<string>? warnings = null) =>
        GatePlanner.Plan(_root, warnings).Where(s => s.Kind is GateStepKind.PackageUpdate or GateStepKind.VerifyAfterUpdate).ToList();

    [Theory]
    [InlineData("ref: refs/heads/dev\n")]
    [InlineData("ref: refs/heads/main\n")]
    [InlineData("ref: refs/heads/release/1.2\n")]
    [InlineData(Detached)]
    public void AProtectedSuperprojectPlansNoUpdateAnywhereAndSaysSo(string head)
    {
        Repo(head, On("feature/x"));
        Write(".aidevhelpers/repo-rules.json", "{ \"protectedBranches\": [\"release/*\"] }");
        var warnings = new List<string>();

        Assert.Empty(Updates(warnings));
        Assert.Contains(warnings, w => w.Contains("protected", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AWorkBranchPlansAnUpdateForEachRepo()
    {
        Repo(On("feature/x"), On("wip"));

        Assert.Equal(2, Updates().Count);
    }

    [Theory]
    [InlineData("ref: refs/heads/dev\n")]
    [InlineData("ref: refs/heads/release/1.2\n")]
    [InlineData(Detached)]
    public void AProtectedSubmoduleGetsNoUpdateButKeepsItsChecks(string head)
    {
        Repo(On("feature/x"), head);
        Write(".aidevhelpers/repo-rules.json", "{ \"protectedBranches\": [\"release/*\"] }");
        var warnings = new List<string>();

        var steps = GatePlanner.Plan(_root, warnings);

        Assert.Null(Assert.Single(steps, s => s.Kind == GateStepKind.PackageUpdate).WorkingDirectory);
        Assert.Contains(steps, s => s.Name == "external/Plugins: dotnet build");
        Assert.Contains(warnings, w => w.Contains("external/Plugins", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheLitePlanIgnoresAnExcludedSubmodule(bool excluded)
    {
        Repo(On("feature/x"), On("wip"));
        Write("external/Plugins/P.csproj", "<Project />");
        Write("external/Plugins/P.cs", string.Empty);
        Write(".claude/reference/lite-gate.md", "```lite\nif changed external/**: echo fired\ntool: lint_check root={root}\n```\n");
        if (excluded)
        {
            Write(".aidevhelpers/repo-rules.json", "{ \"gateExcludeSubmodules\": [\"external/Plugins\"] }");
        }

        var names = LitePlanner.Plan(_root, ["external/Plugins/P.cs"]).Select(s => s.Name).ToList();

        Assert.Equal(!excluded, names.Contains("echo fired"));
        Assert.Contains(names, n => n.StartsWith("lint_check", StringComparison.Ordinal));
    }

    private sealed class LiteCommitter(List<string> log, bool pending, bool refuse) : ICommitter
    {
        public IReadOnlyList<CommitResult>? Commits { get; init; }

        public bool CancelsLite { get; init; }

        public Task<string?> BlockedAsync(string repo, CancellationToken ct = default) => Task.FromResult<string?>(null);

        public Task<bool> IsPendingAsync(string repo, CancellationToken ct = default) => Task.FromResult(pending);

        public Task<IReadOnlyList<CommitResult>> CommitLiteAsync(string root, IReadOnlyList<string> skipPaths, CancellationToken ct = default)
        {
            log.Add("commit-lite skip=" + string.Join(",", skipPaths));
            if (CancelsLite)
            {
                throw new OperationCanceledException();
            }

            return Task.FromResult<IReadOnlyList<CommitResult>>(Commits ?? [new CommitResult(root, !refuse, refuse ? "merge in progress" : null)]);
        }

        public Task<string> CommitPackageAsync(GateStep step, string packageId, PackageApply change, CancellationToken ct = default) => Task.FromResult("sha");

        public Task<string> HeadAsync(string repo, CancellationToken ct = default) => Task.FromResult("sha");

        public Task<string?> RevertAsync(string repo, string sha, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private sealed class LiteRunner(List<string> log) : IGateRunner
    {
        public Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
        {
            log.Add("run " + step.Name);
            return Task.FromResult((0, string.Empty));
        }
    }

    private async Task<(IReadOnlyList<GateStepResult> Results, List<string> Log)> Gated(GateMode mode, bool pending = true, bool refuse = false)
    {
        Write(".claude/reference/lite-gate.md", "```lite\necho pre\n```\n");
        Write(".claude/reference/full-gate.md", "```gate\necho full\n```\n");
        Write(".aidevhelpers/repo-rules.json", "{ \"packageUpdates\": false, \"gateExcludeSubmodules\": [\"external/Other\"] }");
        var log = new List<string>();
        var results = await Gate.RunAsync(_root, mode, _ => Task.FromResult<IReadOnlyList<string>>(["a.cs"]), new LiteRunner(log), new LiteCommitter(log, pending, refuse));
        return (results, log);
    }

    [Fact]
    public async Task ALiteRunCommitsPendingChangesBeforeTheFirstStep()
    {
        Repo(On("feature/x"), On("wip"));

        var (_, log) = await Gated(GateMode.Lite);

        Assert.Equal(["commit-lite skip=external/Other", "run echo pre"], log);
    }

    [Theory]
    [InlineData(GateMode.Full, "feature/x", true)]
    [InlineData(GateMode.Lite, "main", true)]
    [InlineData(GateMode.Lite, "feature/x", false)]
    public async Task NoLiteCommitInFullModeOnAProtectedBranchOrWithACleanTree(GateMode mode, string branch, bool pending)
    {
        Repo(On(branch), On("wip"));

        var (_, log) = await Gated(mode, pending);

        Assert.DoesNotContain(log, l => l.StartsWith("commit-lite", StringComparison.Ordinal));
        Assert.Contains(log, l => l.StartsWith("run ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARefusedLiteCommitStopsTheGate()
    {
        Repo(On("feature/x"), On("wip"));

        var (results, log) = await Gated(GateMode.Lite, refuse: true);

        Assert.False(Assert.Single(results).Passed);
        Assert.Single(log);
    }

    [Fact]
    public async Task ALiteRunWithNothingToRunSaysSoAndStillCommits()
    {
        Repo(On("feature/x"), On("wip"));
        Write(".claude/reference/lite-gate.md", "```lite\nif changed *.md: echo pre\n```\n");
        Write(".aidevhelpers/repo-rules.json", "{ \"packageUpdates\": false }");
        var log = new List<string>();

        var results = await Gate.RunAsync(_root, GateMode.Lite, _ => Task.FromResult<IReadOnlyList<string>>(["a.cs"]), new LiteRunner(log), new LiteCommitter(log, pending: true, refuse: false));

        var note = Assert.Single(results);
        Assert.True(note.Passed);
        Assert.Contains("Nothing to run", note.Output, StringComparison.Ordinal);
        Assert.Equal(["commit-lite skip="], log);
    }

    [Fact]
    public async Task AffectedTestsJoinTheTestLinesAndAFailingProviderStopsBeforeTheCommit()
    {
        Repo(On("feature/x"), On("wip"));
        Write("t/T.Tests.csproj", "<Project />");
        Write(".claude/reference/lite-gate.md", "```lite\nforeach test-project echo {project}\n```\n");
        Write(".aidevhelpers/repo-rules.json", "{ \"packageUpdates\": false }");
        var log = new List<string>();
        Task<IReadOnlyList<string>> Changed(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(["a.cs"]);

        await Gate.RunAsync(_root, GateMode.Lite, Changed, new LiteRunner(log), new LiteCommitter(log, pending: false, refuse: false),
            affectedTests: (_, _) => Task.FromResult<IReadOnlyList<string>>(["t/T.Tests.csproj"]));

        Assert.Equal(["run echo t/T.Tests.csproj"], log);
        log.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Gate.RunAsync(_root, GateMode.Lite, Changed, new LiteRunner(log), new LiteCommitter(log, pending: true, refuse: false),
            affectedTests: (_, _) => throw new InvalidOperationException("no index")));
        Assert.Empty(log);
    }

    private void Project(string path, params string[] references) =>
        Write(path, "<Project>" + string.Concat(references.Select(r => $"<ProjectReference Include=\"{r}\" />")) + "</Project>");

    private AppliedPackage Applied(string? folder, params string[] projects) =>
        new(
            new GateStep("u", "dotnet", [], Kind: GateStepKind.PackageUpdate, WorkingDirectory: folder is null ? null : Path.Combine(_root, folder)),
            "Pkg",
            new PackageApply(PackageApplyResult.Applied, Projects: projects),
            "sha");

    [Fact]
    public void VerifyStepsCoverTheReferencingProjectAndTheTestsThatReachIt()
    {
        Project("A/A.csproj");
        Project("B/B.csproj");
        Project("C/C.csproj", "..\\A\\A.csproj");
        Project("T/T.Tests.csproj", "..\\C\\C.csproj");

        var steps = LitePlanner.VerifySteps(_root, [Applied(null, "A/A.csproj")]);

        Assert.Equal(
            ["dotnet build -c Debug -m:1 A/A.csproj", "dotnet test -c Debug --filter Category!=Tpm T/T.Tests.csproj"],
            steps.Select(s => s.CommandText));
        Assert.Empty(LitePlanner.VerifySteps(_root, []));
    }

    [Fact]
    public void ASubmodulePackageIsAlsoCheckedInItsRootConsumers()
    {
        Write(".gitmodules", "[submodule \"s\"]\n\tpath = external/S\n\turl = https://example.test/s\n");
        Project("external/S/L/L.csproj");
        Project("App/App.csproj", "..\\external\\S\\L\\L.csproj");

        var steps = LitePlanner.VerifySteps(_root, [Applied("external/S", "L/L.csproj")]);

        Assert.Equal(["dotnet build -c Debug -m:1 L/L.csproj", "dotnet build -c Debug -m:1 App/App.csproj"], steps.Select(s => s.CommandText));
        Assert.Equal(Path.Combine(_root, "external", "S"), steps[0].WorkingDirectory);
        Assert.Null(steps[1].WorkingDirectory);
    }

    private sealed class OnePackage(List<string> log) : IPackageUpdater
    {
        public Task<IReadOnlyList<string>> PlanAsync(GateStep step, CancellationToken ct = default)
        {
            log.Add("plan");
            return Task.FromResult<IReadOnlyList<string>>(["Pkg"]);
        }

        public Task<PackageApply> ApplyAsync(GateStep step, string packageId, CancellationToken ct = default)
        {
            log.Add("apply");
            return Task.FromResult(new PackageApply(PackageApplyResult.Applied));
        }

        public Task<IReadOnlyList<string>> RestoreAsync(GateStep step, string packageId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    [Theory]
    [InlineData("feature/x", "commit-lite skip=|run echo pre|plan|apply|plan|apply")]
    [InlineData("main", "run echo pre")]
    public async Task OnlyAWorkBranchReachesTheUpdaterAndTheCommitter(string branch, string expected)
    {
        Repo(On(branch), On("wip"));
        Write(".claude/reference/lite-gate.md", "```lite\necho pre\n```\n");
        var log = new List<string>();

        await Gate.RunAsync(_root, GateMode.Lite, _ => Task.FromResult<IReadOnlyList<string>>(["a.cs"]), new LiteRunner(log), new LiteCommitter(log, pending: true, refuse: false), new OnePackage(log));

        Assert.Equal(expected.Split('|'), log.Where(l => !l.StartsWith("commit-lite skip=external", StringComparison.Ordinal)));
    }

    [Fact]
    public void AProtectedPatternInTheSubmodulesOwnFileDoesNotProtectIt()
    {
        Repo(On("feature/x"), On("release/1"));
        Write("external/S/.aidevhelpers/repo-rules.json", "{ \"protectedBranches\": [\"release/*\"] }");

        Assert.Equal(2, LitePlanner.Plan(_root, ["a.cs"]).Count(s => s.Kind == GateStepKind.PackageUpdate));
    }

    [Fact]
    public async Task TheChangedFilesAreReadOnceBeforeTheCommit()
    {
        Repo(On("feature/x"), On("wip"));
        Write(".claude/reference/lite-gate.md", "```lite\nif changed *.cs: echo cs\nif changed *.md: echo md\n```\n");
        Write(".aidevhelpers/repo-rules.json", "{ \"packageUpdates\": false }");
        var log = new List<string>();
        var reads = 0;
        // A commit would change the set, so the provider reports what the committer's log says.
        Task<IReadOnlyList<string>> Changed(CancellationToken ct)
        {
            reads++;
            return Task.FromResult<IReadOnlyList<string>>([log.Count == 0 ? "a.cs" : "a.md"]);
        }

        await Gate.RunAsync(_root, GateMode.Lite, Changed, new LiteRunner(log), new LiteCommitter(log, pending: true, refuse: false));

        Assert.Equal(1, reads);
        Assert.Equal(["commit-lite skip=", "run echo cs"], log);
    }

    [Fact]
    public async Task AReferenceWithOnlyAnOutdatedLineHasNothingToRunWhenOptedOut()
    {
        Write(".claude/reference/full-gate.md", "```gate\ndotnet list package --outdated\n```\n");
        Write(".aidevhelpers/repo-rules.json", "{ \"packageUpdates\": false }");
        var log = new List<string>();

        var results = await Gate.RunAsync(_root, GateMode.Full, _ => throw new InvalidOperationException(), new LiteRunner(log), new LiteCommitter(log, pending: true, refuse: false));

        Assert.Contains("Nothing to run", Assert.Single(results).Output, StringComparison.Ordinal);
        Assert.Empty(log);
    }

    [Fact]
    public void TheSamePackageInTwoReposIsCheckedPerRepoWithMsBuildBeforeTheTest()
    {
        Write(".gitmodules", "[submodule \"s\"]\n\tpath = external/S\n\turl = https://example.test/s\n");
        Write(".claude/reference/lite-gate.md", "```lite\nforeach test-project {msbuild} -restore {project}\nforeach test-project dotnet test --no-build {project}\n```\n");
        Project("T/T.Tests.csproj");
        Project("external/S/U/U.Tests.csproj");

        var steps = LitePlanner.VerifySteps(_root, [Applied(null, "T/T.Tests.csproj"), Applied("external/S", "U/U.Tests.csproj")], "M.exe");

        Assert.Equal(
            ["M.exe -restore T/T.Tests.csproj", "dotnet test --no-build T/T.Tests.csproj", "dotnet test -c Debug --filter Category!=Tpm U/U.Tests.csproj"],
            steps.Select(s => s.CommandText));
    }

    [Fact]
    public void ASubmodulesOwnLiteBlockIsUsedForItsLines()
    {
        Repo(On("feature/x"), On("wip"));
        Write("external/Plugins/.claude/reference/lite-gate.md", "```lite\necho plugins\n```\n");

        var step = Assert.Single(LitePlanner.Plan(_root, ["external/Plugins/x.cs"]), s => s.Kind == GateStepKind.Command);

        Assert.Equal("echo plugins", step.CommandText);
        Assert.Equal(Path.Combine(_root, "external", "Plugins"), step.WorkingDirectory);
    }

    [Theory]
    [InlineData(true, "plan|apply|plan|apply", 0)]
    [InlineData(false, "plan|apply|plan|apply", 0)]
    public async Task LiteNeverSkipsTheUpdateForADirtyTree(bool dirty, string tail, int skips)
    {
        var (log, warnings) = await UpdateRun(GateMode.Lite, dirty);

        Assert.EndsWith(tail, string.Join("|", log), StringComparison.Ordinal);
        Assert.Equal(skips, warnings.Count(w => w.Contains("uncommitted", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task FullModeSkipsTheUpdateOfADirtyRepoAndReportsIt()
    {
        var (log, warnings) = await UpdateRun(GateMode.Full, dirty: true);

        Assert.DoesNotContain("plan", log);
        Assert.Contains("run echo full", log);
        Assert.Equal(2, warnings.Count(w => w.Contains("uncommitted", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task FullModeUpdatesACleanRepo()
    {
        var (log, warnings) = await UpdateRun(GateMode.Full, dirty: false);

        Assert.Contains("plan", log);
        Assert.DoesNotContain(warnings, w => w.Contains("uncommitted", StringComparison.Ordinal));
    }

    private async Task<(List<string> Log, List<string> Warnings)> UpdateRun(GateMode mode, bool dirty)
    {
        Repo(On("feature/x"), On("wip"));
        Write(".claude/reference/full-gate.md", "```gate\necho full\n```\n");
        Write(".claude/reference/lite-gate.md", "```lite\necho lite\n```\n");
        var log = new List<string>();
        var warnings = new List<string>();

        await Gate.RunAsync(_root, mode, _ => Task.FromResult<IReadOnlyList<string>>(["a.cs"]), new LiteRunner(log), new LiteCommitter(log, dirty, refuse: false), new OnePackage(log), warnings: warnings);

        return (log, warnings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheLiteCommitIsReportedWithItsUndoCommandsEvenWhenALaterRepoFails(bool ok)
    {
        Repo(On("feature/x"), On("wip"));
        Write(".claude/reference/lite-gate.md", "```lite\necho lite\n```\n");
        var committer = new LiteCommitter([], pending: true, refuse: false)
        {
            Commits = [new CommitResult("external/Plugins", true, Sha: "abc", Notes: ["a note"]), new CommitResult(".", ok, ok ? null : "hook", Sha: ok ? "def" : null)],
        };

        var results = await Gate.RunAsync(_root, GateMode.Lite, _ => Task.FromResult<IReadOnlyList<string>>(["a.cs"]), new LiteRunner([]), committer, new OnePackage([]));

        Assert.Equal(ok, results[0].Passed);
        Assert.Contains("git revert --no-edit abc", results[0].Output, StringComparison.Ordinal);
        Assert.Contains("a note", results[0].Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACancelDuringTheLiteCommitIsReportedAsCancelled()
    {
        Repo(On("feature/x"), On("wip"));
        Write(".claude/reference/lite-gate.md", "```lite\necho lite\n```\n");
        var log = new List<string>();

        var results = await Gate.RunAsync(_root, GateMode.Lite, _ => Task.FromResult<IReadOnlyList<string>>(["a.cs"]), new LiteRunner(log), new LiteCommitter(log, pending: true, refuse: false) { CancelsLite = true });

        Assert.Contains("Cancelled", Assert.Single(results).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASecondSubmodulePathWithTheSameUrlIsGuardedToo()
    {
        Repo(On("feature/x"), On("wip"));
        Write(".gitmodules", "[submodule \"a\"]\n\tpath = external/Plugins\n\turl = https://example.test/p\n[submodule \"b\"]\n\tpath = external/Copy\n\turl = https://example.test/p\n");
        Write("external/Copy/.git/HEAD", "ref: refs/heads/dev\n");
        var log = new List<string>();

        await Gate.RunAsync(_root, GateMode.Lite, _ => Task.FromResult<IReadOnlyList<string>>([]), new LiteRunner(log), new LiteCommitter(log, pending: true, refuse: false));

        Assert.Contains("commit-lite skip=external/Copy", log);
    }

    [Fact]
    public void TheLitePlanSkipsTheUpdateOnAProtectedBranch()
    {
        Repo(On("main"), On("feature/x"));

        var steps = LitePlanner.Plan(_root, []);

        Assert.DoesNotContain(steps, s => s.Kind is GateStepKind.PackageUpdate or GateStepKind.VerifyAfterUpdate);
    }
}
