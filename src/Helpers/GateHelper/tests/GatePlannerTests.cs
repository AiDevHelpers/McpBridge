using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class GatePlannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-helper-tests", Guid.NewGuid().ToString("N"));

    public GatePlannerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void ReferenceFileWinsOverDetection()
    {
        Write("App.sln", string.Empty);
        Write(".claude/reference/full-gate.md", "# Gate\n\n```gate\n# comment\ndotnet build App.sln\n! dotnet list App.sln package --outdated\ndotnet test App.sln\n```\n");

        var steps = GatePlanner.Plan(_root);

        Assert.Equal(3, steps.Count);
        Assert.Equal(GateStepKind.PackageUpdate, steps[0].Kind);
        Assert.Equal(["App.sln"], steps[0].Arguments);
        Assert.False(steps[0].AllowFailure);
        Assert.Equal("dotnet", steps[1].Tool);
        Assert.Equal(["build", "App.sln"], steps[1].Arguments);
        Assert.Equal(["test", "App.sln"], steps[2].Arguments);
        Assert.DoesNotContain(steps, s => s.Arguments.Contains("--outdated"));
    }

    [Fact]
    public void ReferenceOutdatedLineInAnyVerbOrderBecomesTheUpdateStep()
    {
        Write("App.slnx", string.Empty);
        Write(".claude/reference/full-gate.md", "```gate\ndotnet package list App.slnx --outdated\n```\n");

        var steps = GatePlanner.Plan(_root);

        Assert.Equal([GateStepKind.PackageUpdate, GateStepKind.Command, GateStepKind.Command], steps.Select(s => s.Kind).ToList());
        Assert.DoesNotContain(steps.Skip(1), s => s.Arguments.Contains("--outdated"));
    }

    [Theory]
    [InlineData("dotnet list package --outdated", false)]
    [InlineData("! dotnet list package --outdated", false)]
    [InlineData("dotnet list App.sln package --outdated --include-transitive", false)]
    [InlineData("dotnet package list --outdated", false)]
    [InlineData("dotnet package list App.sln --outdated", false)]
    [InlineData("dotnet list package --vulnerable", true)]
    [InlineData("dotnet list package --deprecated", true)]
    [InlineData("dotnet list package", true)]
    [InlineData("pip list --outdated", true)]
    public void OnlyTheDotnetOutdatedLineIsReplacedByTheUpdate(string line, bool kept)
    {
        Write("App.sln", string.Empty);
        Write(".claude/reference/full-gate.md", "```gate\n" + line + "\n```\n");

        var steps = GatePlanner.Plan(_root);

        // The update, plus the added root build and test.
        Assert.Equal(kept ? 4 : 3, steps.Count);
        Assert.Equal(GateStepKind.PackageUpdate, steps[0].Kind);
    }

    [Fact]
    public void ReferenceVulnerableAndPlainListLinesAreKept()
    {
        Write("App.sln", string.Empty);
        Write(".claude/reference/full-gate.md", "```gate\ndotnet list App.sln package --vulnerable\ndotnet list App.sln package\npip list --outdated\n```\n");

        var steps = GatePlanner.Plan(_root);

        Assert.Equal(GateStepKind.PackageUpdate, steps[0].Kind);
        Assert.Equal(["list", "App.sln", "package", "--vulnerable"], steps[2].Arguments);
        Assert.Equal(["list", "App.sln", "package"], steps[3].Arguments);
        Assert.Equal(["list", "--outdated"], steps[4].Arguments);
        Assert.Equal(6, steps.Count);
    }

    [Fact]
    public void SolutionSelectorPrefersSlnxOverSln()
    {
        Write("App.slnx", string.Empty);
        Write("App.sln", string.Empty);
        Write("App.slnf", string.Empty);

        var steps = GatePlanner.DetectStack(_root);

        Assert.Equal(["App.slnx"], steps[0].Arguments);
    }

    [Fact]
    public void TwoSolutionsOfTheSameKindAreAnError()
    {
        Write("A.sln", string.Empty);
        Write("B.sln", string.Empty);

        Assert.Throws<InvalidOperationException>(() => GatePlanner.DetectStack(_root));
    }

    [Fact]
    public void QuotedArgumentsStayOneArgumentWithoutTheQuotes()
    {
        var steps = GatePlanner.FromReference("```gate\npwsh -NoProfile -Command \"exit 1\"\n```\n");

        Assert.Equal(["-NoProfile", "-Command", "exit 1"], steps[0].Arguments);
    }

    [Fact]
    public void ReferenceFileWithoutGateBlockIsAnError()
    {
        Write(".claude/reference/full-gate.md", "# Gate\nNo commands here.\n");

        Assert.Throws<InvalidOperationException>(() => GatePlanner.Plan(_root));
    }

    [Fact]
    public void DetectsDotnetAndNpmStacks()
    {
        Write("App.sln", string.Empty);
        Write("web/package.json", "{ \"scripts\": { \"build\": \"tsc\", \"test\": \"vitest\", \"deploy\": \"x\" } }");

        var names = GatePlanner.DetectStack(_root).Select(s => s.Name).ToList();

        Assert.Equal(
            ["dotnet package update", "dotnet clean", "dotnet build", "dotnet lint", "dotnet format", "dotnet test"],
            names.Take(6));
    }

    [Fact]
    public void DotnetDefaultBuildsWithWarningsAsErrors()
    {
        Write("App.sln", string.Empty);

        var steps = GatePlanner.DetectStack(_root);

        Assert.Contains(steps, s => s.Name == "dotnet build" && s.Arguments.Contains("-warnaserror"));
        Assert.DoesNotContain(steps, s => s.Name == "dotnet rebuild");
    }

    [Fact]
    public void DetectsOnlyKnownNpmScripts()
    {
        Write("package.json", "{ \"scripts\": { \"build\": \"tsc\", \"deploy\": \"x\" } }");

        var names = GatePlanner.DetectStack(_root).Select(s => s.Name).ToList();

        Assert.Contains("npm run build", names);
        Assert.DoesNotContain("npm run deploy", names);
    }

    [Fact]
    public void NoKnownStackIsAnError()
    {
        Assert.Throws<InvalidOperationException>(() => GatePlanner.DetectStack(_root));
    }

    private sealed class FakeRunner(Dictionary<string, int> exitCodes) : IGateRunner
    {
        public List<string> Ran { get; } = [];

        public Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
        {
            Ran.Add(step.Name);
            return Task.FromResult((exitCodes.GetValueOrDefault(step.Name, 0), "output of " + step.Name));
        }
    }

    [Fact]
    public async Task RunnerStopsAtTheFirstFailureAndSkipsTheRest()
    {
        var steps = new List<GateStep>
        {
            new("build", "dotnet", ["build"]),
            new("test", "dotnet", ["test"]),
            new("lint", "npm", ["run", "lint"]),
        };
        var runner = new FakeRunner(new() { ["test"] = 1 });

        var results = await GateRunner.RunAsync(steps, _root, runner);

        Assert.True(results[0].Passed);
        Assert.False(results[1].Passed);
        Assert.True(results[2].Skipped);
        Assert.Equal(["build", "test"], runner.Ran);
    }

    [Fact]
    public async Task AdvisoryStepFailureDoesNotStopTheGate()
    {
        var steps = new List<GateStep>
        {
            new("outdated", "npm", ["outdated"], AllowFailure: true),
            new("test", "npm", ["test"]),
        };
        var runner = new FakeRunner(new() { ["outdated"] = 1 });

        var results = await GateRunner.RunAsync(steps, _root, runner);

        Assert.True(results[0].Passed);
        Assert.True(results[1].Passed);
        Assert.Equal(["outdated", "test"], runner.Ran);
    }

    [Theory]
    [InlineData(null, GateMode.Full)]
    [InlineData("", GateMode.Full)]
    [InlineData("full", GateMode.Full)]
    [InlineData("LITE", GateMode.Lite)]
    [InlineData(" Lite ", GateMode.Lite)]
    public void ModeIsCaseInsensitiveAndEmptyIsFull(string? text, GateMode expected)
    {
        Assert.Equal(expected, GatePlanner.ParseMode(text));
    }

    [Fact]
    public void UnknownModeIsAnError()
    {
        Assert.Throws<ArgumentException>(() => GatePlanner.ParseMode("quick"));
    }

    [Fact]
    public void OptOutDropsThePackageUpdateStepWithNoReplacement()
    {
        Write("App.sln", string.Empty);
        Write(".aidevhelpers/repo-rules.json", "{ \"packageUpdates\": false }");

        var steps = GatePlanner.Plan(_root);

        Assert.DoesNotContain(steps, s => s.Kind == GateStepKind.PackageUpdate);
        Assert.Contains(steps, s => s.Name == "dotnet build");
    }

    [Fact]
    public void NonBooleanPackageUpdatesStaysOnWithAWarning()
    {
        Write("App.sln", string.Empty);
        Write(".aidevhelpers/repo-rules.json", "{ \"packageUpdates\": \"no\" }");
        var warnings = new List<string>();

        var steps = GatePlanner.Plan(_root, warnings);

        Assert.Contains(steps, s => s.Kind == GateStepKind.PackageUpdate);
        Assert.Single(warnings);
    }

    [Fact]
    public void UnparsableRepoRulesIsAPlanError()
    {
        Write("App.sln", string.Empty);
        Write(".aidevhelpers/repo-rules.json", "{ not json");

        Assert.Throws<InvalidOperationException>(() => GatePlanner.Plan(_root));
    }

    [Fact]
    public void DevAndMainAreAlwaysProtectedWipIsNotAndTheKeyAddsEntries()
    {
        Write(".aidevhelpers/repo-rules.json", "{ \"protectedBranches\": [\"release/*\"] }");

        var options = GateRepoOptions.Read(_root);

        Assert.False(options.IsProtected("wip"));
        Assert.True(options.IsProtected("dev"));
        Assert.True(options.IsProtected("main"));
        Assert.True(options.IsProtected("release/1.2"));
        Assert.False(options.IsProtected("release"));
        Assert.False(options.IsProtected("release/1/x"));
        Assert.False(options.IsProtected("feature/x"));
    }

    [Fact]
    public void AnEmptyProtectedBranchesListStillProtectsDevAndMain()
    {
        Write(".aidevhelpers/repo-rules.json", "{ \"protectedBranches\": [] }");

        var options = GateRepoOptions.Read(_root);

        Assert.True(options.IsProtected("dev"));
        Assert.True(options.IsProtected("main"));
    }

    [Fact]
    public void DetachedHeadIsProtected()
    {
        Assert.True(GateRepoOptions.Read(_root).IsProtected(null));
    }

    private sealed class FakeUpdater(IReadOnlyList<string> packages, Dictionary<string, PackageApplyResult> results, List<string> log) : IPackageUpdater
    {
        public Task<IReadOnlyList<string>> PlanAsync(GateStep step, CancellationToken ct = default) => Task.FromResult(packages);

        public Task<PackageApply> ApplyAsync(GateStep step, string packageId, CancellationToken ct = default)
        {
            log.Add("apply " + packageId);
            return Task.FromResult(new PackageApply(results.GetValueOrDefault(packageId, PackageApplyResult.Applied)));
        }

        public Task<IReadOnlyList<string>> RestoreAsync(GateStep step, string packageId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class FakeCommitter(List<string> log) : ICommitter
    {
        public Task<bool> IsPendingAsync(string repo, CancellationToken ct = default) => Task.FromResult(false);

        public Task<IReadOnlyList<CommitResult>> CommitLiteAsync(string root, IReadOnlyList<string> skipPaths, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CommitResult>>([]);

        public Task<string> CommitPackageAsync(GateStep step, string packageId, PackageApply change, CancellationToken ct = default)
        {
            log.Add("commit " + packageId);
            return Task.FromResult("sha");
        }

        public Task<string> HeadAsync(string repo, CancellationToken ct = default) => Task.FromResult("sha");

        public Task<string?> RevertAsync(string repo, string sha, CancellationToken ct = default) => Task.FromResult<string?>(null);

        public Task<string?> BlockedAsync(string repo, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private static GateStep UpdateStep() => new("dotnet package update", "dotnet", ["App.sln"], Kind: GateStepKind.PackageUpdate);

    [Fact]
    public async Task EachAppliedPackageIsCommittedBeforeTheNextIsApplied()
    {
        var log = new List<string>();
        var runner = new FakeRunner(new());

        var results = await GateRunner.RunAsync([UpdateStep()], _root, runner, updater: new FakeUpdater(["A", "B"], new(), log), committer: new FakeCommitter(log));

        Assert.True(results[0].Passed);
        Assert.Equal(["apply A", "commit A", "apply B", "commit B"], log);
    }

    [Fact]
    public async Task ASkippedPackageCommitsNothingAndTheLoopContinues()
    {
        var log = new List<string>();
        var results = await GateRunner.RunAsync(
            [UpdateStep()],
            _root,
            new FakeRunner(new()),
            updater: new FakeUpdater(["A", "B"], new() { ["A"] = PackageApplyResult.Skipped }, log),
            committer: new FakeCommitter(log));

        Assert.True(results[0].Passed);
        Assert.Equal(["apply A", "apply B", "commit B"], log);
    }

    [Fact]
    public async Task AFailedPackageDoesNotStopTheOthersAndTheStepStillFails()
    {
        var log = new List<string>();
        var results = await GateRunner.RunAsync(
            [UpdateStep(), new GateStep("build", "dotnet", ["build"])],
            _root,
            new FakeRunner(new()),
            updater: new FakeUpdater(["A", "B"], new() { ["A"] = PackageApplyResult.Failed }, log),
            committer: new FakeCommitter(log));

        Assert.False(results[0].Passed);
        Assert.False(results[1].Skipped);
        Assert.Equal(["apply A", "apply B", "commit B"], log);
    }

    [Fact]
    public async Task AMissingUpdaterFailsThePackageStepAndRunsNothing()
    {
        var runner = new FakeRunner(new());

        var results = await GateRunner.RunAsync([UpdateStep()], _root, runner);

        Assert.False(results[0].Passed);
        Assert.Empty(runner.Ran);
    }

    [Fact]
    public async Task ANonCommandStepIsRefusedByTheCommandRunner()
    {
        var runner = new FakeRunner(new());
        var tool = new GateStep("lint", "lint_check", ["root=."], Kind: GateStepKind.Tool);

        await Assert.ThrowsAsync<InvalidOperationException>(() => GateRunner.RunAsync([tool], _root, runner));
        Assert.Empty(runner.Ran);
    }

    private static string LiteMarkdown(params string[] lines) => "```lite\n" + string.Join("\n", lines) + "\n```\n";

    [Fact]
    public void ForEachFileLineKeepsItsExactArguments()
    {
        var line = LiteGate.Parse(LiteMarkdown("if changed *.cs: foreach file include=*.cs exclude=**/tests/** tool: string_scan path={file}")).Single();

        Assert.Equal(LiteLineKind.Tool, line.Kind);
        Assert.Equal("string_scan", line.Tool);
        Assert.Equal(["path={file}"], line.Arguments);
        Assert.Equal(["*.cs"], line.Globs);
        Assert.Equal("file", line.ForEachKind);
        Assert.Equal("*.cs", line.Filters["include"]);
        Assert.Equal("**/tests/**", line.Filters["exclude"]);
    }

    [Fact]
    public void CommandLineSplitsIntoToolAndArguments()
    {
        var line = LiteGate.Parse(LiteMarkdown("if changed *.ts: npm --prefix src/a run build")).Single();

        Assert.Equal(LiteLineKind.Command, line.Kind);
        Assert.Equal("npm", line.Tool);
        Assert.Equal(["--prefix", "src/a", "run", "build"], line.Arguments);
        Assert.Equal(["*.ts"], line.Globs);
    }

    [Fact]
    public void CoversLineAppliesToTheNextCommandOnly()
    {
        var lines = LiteGate.Parse(LiteMarkdown("# covers: build src/x.sln", "dotnet build src/x.sln", "dotnet test src/x.sln"));

        Assert.Equal("build src/x.sln", lines[0].Covers);
        Assert.Null(lines[1].Covers);
    }

    [Fact]
    public void UnknownToolIsAnError()
    {
        Assert.Throws<InvalidOperationException>(() => LiteGate.Parse(LiteMarkdown("tool: nope root={root}")));
    }

    [Fact]
    public void UnknownForEachKindIsAnError()
    {
        Assert.Throws<InvalidOperationException>(() => LiteGate.Parse(LiteMarkdown("foreach bogus tool: lint_check root={root}")));
    }

    [Fact]
    public void IfChangedWithoutAColonIsAnError()
    {
        Assert.Throws<InvalidOperationException>(() => LiteGate.Parse(LiteMarkdown("if changed *.cs tool: lint_check root={root}")));
    }

    [Fact]
    public void EmptyAndUnclosedLiteBlocksAreErrors()
    {
        Assert.Throws<InvalidOperationException>(() => LiteGate.Parse("```lite\n```\n"));
        Assert.Throws<InvalidOperationException>(() => LiteGate.Parse("```lite\ndotnet build\n"));
        Assert.Throws<InvalidOperationException>(() => LiteGate.Parse("# no block here\n"));
    }

    [Theory]
    [InlineData("wip", true, false, ChangedBase.PreviousCommit)]
    [InlineData("wip", true, true, ChangedBase.Head)]
    [InlineData("dev", false, true, ChangedBase.Head)]
    [InlineData("main", false, false, ChangedBase.Head)]
    [InlineData(null, false, false, ChangedBase.Head)]
    [InlineData("feature/x", true, true, ChangedBase.MergeBaseWithWip)]
    [InlineData("feature/x", true, false, ChangedBase.MergeBaseWithWip)]
    [InlineData("feature/x", false, true, ChangedBase.Head)]
    [InlineData("feature/x", false, false, ChangedBase.PreviousCommit)]
    public void BaseFollowsTheBranchRule(string? branch, bool wipExists, bool dirty, ChangedBase expected)
    {
        Assert.Equal(expected, ChangedFilesBase.Choose(branch, wipExists, dirty, hasHead: true, hasParent: true));
    }

    [Fact]
    public void AProtectedWorkBranchIsMeasuredAgainstHeadNotWip()
    {
        Assert.Equal(ChangedBase.Head, ChangedFilesBase.Choose("release/1.2", wipExists: true, dirty: false, hasHead: true, hasParent: true, isProtected: true));
    }

    [Fact]
    public void CleanBranchWithNoParentOrNoHeadUsesTheEmptyTree()
    {
        Assert.Equal(ChangedBase.EmptyTree, ChangedFilesBase.Choose("feature/x", false, false, hasHead: true, hasParent: false));
        Assert.Equal(ChangedBase.EmptyTree, ChangedFilesBase.Choose("feature/x", false, true, hasHead: false, hasParent: false));
    }

    [Theory]
    [InlineData("*.cs", "src/a/Foo.cs", true)]
    [InlineData("*.cs", "src/a/Foo.ts", false)]
    [InlineData("src/*.cs", "src/Foo.cs", true)]
    [InlineData("src/*.cs", "src/a/Foo.cs", false)]
    [InlineData("src/**/*.cs", "src/a/b/Foo.cs", true)]
    [InlineData("**/tests/**", "src/tests/x/a.cs", true)]
    public void GlobsMatchAsDocumented(string glob, string path, bool expected)
    {
        Assert.Equal(expected, LiteExpansion.GlobMatch(glob, path));
    }

    [Fact]
    public void PlaceholdersAreReplacedAndUnknownOnesStay()
    {
        var text = LiteExpansion.Substitute("tool: x root={root} {unknown}", new Dictionary<string, string> { ["root"] = "F:/r" });

        Assert.Equal("tool: x root=F:/r {unknown}", text);
    }

    [Fact]
    public void ChangedFileIsOwnedByTheNearestProject()
    {
        var owners = LiteExpansion.OwnerProjects(["src/A/Sub/Foo.cs"], ["src/A/A.csproj", "src/A/Sub/Sub.csproj"]);

        Assert.Equal(["src/A/Sub/Sub.csproj"], owners);
    }

    [Fact]
    public void SharedPropsSelectEveryProjectUnderItsFolder()
    {
        var owners = LiteExpansion.OwnerProjects(
            ["src/Directory.Packages.props"],
            ["src/A/A.csproj", "src/B/B.csproj", "other/C.csproj"]);

        Assert.Equal(["src/A/A.csproj", "src/B/B.csproj"], owners);
    }

    [Fact]
    public void FileOwnedByNoProjectIsIgnored()
    {
        Assert.Empty(LiteExpansion.OwnerProjects(["docs/readme.md"], ["src/A/A.csproj"]));
    }

    [Fact]
    public void TestProjectsAreFoundByFrameworkOrName()
    {
        Assert.True(LiteExpansion.IsTestProject("tests/Foo.csproj", "<PackageReference Include=\"xunit\" />"));
        Assert.True(LiteExpansion.IsTestProject("src/Foo.Tests/Foo.Tests.csproj", string.Empty));
        Assert.False(LiteExpansion.IsTestProject("src/Foo/Foo.csproj", "<Project />"));
    }

    private static IReadOnlyList<GateStep> Expand(string markdown, string[] changed, string[] projects, string[]? affected = null, string[]? files = null) =>
        LitePlanner.Expand(LiteGate.Parse(markdown), "R:/r", changed, projects, _ => "<Project />", affected ?? [], files ?? changed);

    [Fact]
    public void ToolLineRunsOnlyWhenAMatchingFileChanged()
    {
        var markdown = LiteMarkdown("if changed *.resx,*.cs: tool: resx_check root={root}");

        var hit = Expand(markdown, ["src/a/S.resx"], []).Single();
        Assert.Equal(GateStepKind.Tool, hit.Kind);
        Assert.Equal("resx_check", hit.Tool);
        Assert.Equal(["root=R:/r"], hit.Arguments);
        Assert.Empty(Expand(markdown, ["src/a/x.txt"], []));
    }

    [Fact]
    public void ForEachProjectRunsForChangedNonTestProjectsOnly()
    {
        var markdown = LiteMarkdown("foreach project dotnet build -c Debug {project}");

        var steps = Expand(markdown, ["src/A/x.cs", "src/T/T.cs"], ["src/A/A.csproj", "src/T/T.Tests.csproj"]);

        Assert.Equal(["build", "-c", "Debug", "src/A/A.csproj"], steps.Single().Arguments);
    }

    [Fact]
    public void ForEachTestProjectIncludesAffectedTests()
    {
        var markdown = LiteMarkdown("foreach test-project dotnet test -c Debug {project}");

        var steps = Expand(markdown, ["src/A/x.cs"], ["src/A/A.csproj", "src/T/T.Tests.csproj"], affected: ["src/T/T.Tests.csproj"]);

        Assert.Equal(["test", "-c", "Debug", "src/T/T.Tests.csproj"], steps.Single().Arguments);
    }

    [Fact]
    public void ForEachFileAppliesIncludeAndExcludeAndSubstitutesTheFile()
    {
        var markdown = LiteMarkdown("if changed *.cs: foreach file include=*.cs exclude=**/tests/** tool: string_scan path={file}");

        var steps = Expand(markdown, ["src/a/x.cs", "src/tests/y.cs", "z.md"], []);

        var step = Assert.Single(steps);
        Assert.Equal("string_scan", step.Tool);
        Assert.Equal(["path=" + Path.Combine("R:/r", "src", "a", "x.cs")], step.Arguments);
    }

    [Fact]
    public void EsprojIsNeverAProjectStep()
    {
        var steps = Expand(LiteMarkdown("foreach project dotnet build {project}"), ["web/x.ts"], ["web/App.esproj"]);

        Assert.Empty(steps);
    }

    [Fact]
    public void TheRealLiteBlockParsesWithSeventeenLines()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, LiteGate.ReferencePath.Replace('/', Path.DirectorySeparatorChar))))
        {
            dir = Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        var lines = LiteGate.Parse(File.ReadAllText(Path.Combine(dir!, LiteGate.ReferencePath.Replace('/', Path.DirectorySeparatorChar))));

        Assert.Equal(17, lines.Count);
    }

    [Fact]
    public void LitePlanReadsTheBlockAndExpandsOverTheRealProjects()
    {
        Write(".claude/reference/lite-gate.md", "```lite\nforeach project dotnet build {project}\n```\n");
        Write("src/A/A.csproj", "<Project />");
        Write("src/A/x.cs", string.Empty);
        Write("src/B/B.csproj", "<Project />");

        var step = Assert.Single(LitePlanner.Plan(_root, ["src/A/x.cs"]));

        Assert.Equal(["build", "src/A/A.csproj"], step.Arguments);
    }

    [Fact]
    public void LitePlanWithoutTheBlockFileUsesTheDefaultDotnetLines()
    {
        // A project with no lite block: build and test over the changed projects, and a warning that the default is used.
        Directory.CreateDirectory(Path.Combine(_root, "App"));
        File.WriteAllText(Path.Combine(_root, "App", "App.csproj"), "<Project />");
        var warnings = new List<string>();

        var steps = LitePlanner.Plan(_root, ["App/Program.cs"], warnings: warnings);

        Assert.Single(steps, s => s.Tool == "dotnet" && s.Arguments.Contains("build"));
        Assert.Contains(warnings, w => w.Contains("lite-gate.md", StringComparison.Ordinal));
    }

    [Fact]
    public void NonArrayProtectedBranchesIsAPlanError()
    {
        Write("App.sln", string.Empty);
        Write(".aidevhelpers/repo-rules.json", "{ \"protectedBranches\": \"release/*\" }");

        Assert.Throws<InvalidOperationException>(() => GatePlanner.Plan(_root));
    }
}
