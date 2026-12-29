using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class GateSubmodulesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-submodule-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Folder(string relative) => Directory.CreateDirectory(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private void Gitmodules(string relative, params (string Path, string Url)[] entries)
    {
        Folder(relative);
        var text = string.Concat(entries.Select(e => $"[submodule \"{e.Path}\"]\n\tpath = {e.Path}\n\turl = {e.Url}\n"));
        File.WriteAllText(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar), ".gitmodules"), text);
    }

    [Fact]
    public void NoGitmodulesGivesNoSubmodules()
    {
        Folder("");
        Assert.Empty(GateSubmodules.Discover(_root));
    }

    [Fact]
    public void ListsSubmodulesInFileOrder()
    {
        Gitmodules("", ("external/A", "https://example.test/a.git"), ("external/B", "https://example.test/b.git"));
        Folder("external/A");
        Folder("external/B");

        Assert.Equal(["external/A", "external/B"], GateSubmodules.Discover(_root));
    }

    [Fact]
    public void NestedSubmodulesAreFoundAfterTheirParent()
    {
        Gitmodules("", ("libs/outer", "https://example.test/outer.git"));
        Gitmodules("libs/outer", ("inner", "https://example.test/inner.git"));
        Folder("libs/outer/inner");

        Assert.Equal(["libs/outer", "libs/outer/inner"], GateSubmodules.Discover(_root));
    }

    [Fact]
    public void SameUrlIsCountedOnce()
    {
        Gitmodules("", ("one", "https://example.test/same.git"), ("two", "https://example.test/SAME.git/"));
        Folder("one");
        Folder("two");

        Assert.Equal(["one"], GateSubmodules.Discover(_root));
    }

    [Fact]
    public void FolderNotCheckedOutIsSkipped()
    {
        Gitmodules("", ("missing", "https://example.test/missing.git"));

        Assert.Empty(GateSubmodules.Discover(_root));
    }

    [Fact]
    public void SubmoduleStepsRunInTheirOwnFolder()
    {
        Gitmodules("", ("external/Plugins", "https://example.test/plugins.git"));
        Folder("external/Plugins");
        File.WriteAllText(Path.Combine(_root, "Root.sln"), string.Empty);
        File.WriteAllText(Path.Combine(_root, "external", "Plugins", "Plugins.sln"), string.Empty);

        var steps = GatePlanner.Plan(_root);

        var build = Assert.Single(steps, s => s.Name == "external/Plugins: dotnet build");
        Assert.Equal(Path.Combine(_root, "external", "Plugins"), build.WorkingDirectory);
        Assert.Contains("Plugins.sln", build.Arguments);
    }

    [Fact]
    public void RootPackageUpdateExcludesSubmoduleFolders()
    {
        RootAndPlugins();

        var rootUpdate = Assert.Single(GatePlanner.Plan(_root), s => s.Kind == GateStepKind.PackageUpdate && s.WorkingDirectory is null);

        Assert.Equal(["Root.sln", "--exclude", "external/Plugins"], rootUpdate.Arguments);
    }

    private void RepoRules(string json)
    {
        Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));
        File.WriteAllText(Path.Combine(_root, ".aidevhelpers", "repo-rules.json"), json);
    }

    private void RootAndPlugins()
    {
        Gitmodules("", ("external/Plugins", "https://example.test/plugins.git"));
        Folder("external/Plugins");
        File.WriteAllText(Path.Combine(_root, "Root.sln"), string.Empty);
        File.WriteAllText(Path.Combine(_root, "external", "Plugins", "Plugins.sln"), string.Empty);
    }

    [Fact]
    public void ExcludedSubmoduleStepsAreDroppedWithAWarning()
    {
        RootAndPlugins();
        RepoRules("{ \"gateExcludeSubmodules\": [\"./external/Plugins/\"] }");
        var warnings = new List<string>();

        var steps = GatePlanner.Plan(_root, warnings);

        Assert.DoesNotContain(steps, s => s.WorkingDirectory is not null && s.WorkingDirectory.Contains("Plugins", StringComparison.Ordinal));
        Assert.Contains(steps, s => s.Name == "dotnet build");
        Assert.Contains(warnings, w => w.Contains("external/Plugins", StringComparison.Ordinal));
    }

    [Fact]
    public void ControlRunWithoutTheExcludeKeyKeepsTheSubmoduleSteps()
    {
        RootAndPlugins();

        var steps = GatePlanner.Plan(_root);

        Assert.Contains(steps, s => s.Name == "external/Plugins: dotnet build");
    }

    [Fact]
    public void NonArrayExcludeKeyIsAnError()
    {
        RootAndPlugins();
        RepoRules("{ \"gateExcludeSubmodules\": \"external/Plugins\" }");

        Assert.Throws<InvalidOperationException>(() => GatePlanner.Plan(_root));
    }

    [Fact]
    public void SubmoduleDotnetVerbsAreBuildLintFormatCheckAndTest()
    {
        RootAndPlugins();

        var lines = GatePlanner.Plan(_root)
            .Where(s => s.Name.StartsWith("external/Plugins:", StringComparison.Ordinal) && s.Kind == GateStepKind.Command)
            .Select(s => s.Tool + " " + string.Join(" ", s.Arguments));

        Assert.Equal(
            [
                "dotnet build -c Release -warnaserror --no-incremental Plugins.sln",
                "dotnet format analyzers Plugins.sln --verify-no-changes",
                "dotnet format Plugins.sln --verify-no-changes",
                "dotnet test -c Release --filter Category!=Tpm Plugins.sln",
            ],
            lines);
    }

    [Fact]
    public void DetectedStackNeverPlansAWritingFormatStep()
    {
        RootAndPlugins();

        var formats = GatePlanner.Plan(_root).Where(s => s.Arguments.Contains("format")).ToList();

        Assert.NotEmpty(formats);
        Assert.All(formats, s => Assert.Contains("--verify-no-changes", s.Arguments));
    }

    private void SubmoduleRules(string relative, string json)
    {
        var folder = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar), ".aidevhelpers");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "repo-rules.json"), json);
    }

    private IEnumerable<GateStep> Updates() => GatePlanner.Plan(_root).Where(s => s.Kind == GateStepKind.PackageUpdate);

    [Fact]
    public void ASubmoduleOptOutTurnsOffOnlyItsOwnUpdate()
    {
        RootAndPlugins();
        SubmoduleRules("external/Plugins", "{ \"packageUpdates\": false }");

        var update = Assert.Single(Updates());

        Assert.Null(update.WorkingDirectory);
    }

    [Fact]
    public void AParentOptOutWinsOverAChildOptIn()
    {
        Gitmodules("", ("libs/outer", "https://example.test/outer.git"));
        Gitmodules("libs/outer", ("inner", "https://example.test/inner.git"));
        Folder("libs/outer/inner");
        File.WriteAllText(Path.Combine(_root, "Root.sln"), string.Empty);
        File.WriteAllText(Path.Combine(_root, "libs", "outer", "Outer.sln"), string.Empty);
        File.WriteAllText(Path.Combine(_root, "libs", "outer", "inner", "Inner.sln"), string.Empty);
        SubmoduleRules("libs/outer", "{ \"packageUpdates\": false }");
        SubmoduleRules("libs/outer/inner", "{ \"packageUpdates\": true }");

        var update = Assert.Single(Updates());

        Assert.Null(update.WorkingDirectory);
    }

    private void Write(string relative, string text = "")
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string Line(GateStep s) => s.Kind == GateStepKind.PackageUpdate ? "update " + string.Join(" ", s.Arguments) : s.CommandText;

    [Fact]
    public void FullModeUpdatesEveryRepoFirstThenAddsOnlyUncoveredRootAndSubmoduleSteps()
    {
        RootAndPlugins();
        Write(".claude/reference/full-gate.md", "```gate\ndotnet test external/Plugins/Plugins.sln\n# covers: build Root.sln\npwsh b.ps1\n```\n");

        var lines = GatePlanner.Plan(_root).Select(Line);

        Assert.Equal(
            [
                "update Root.sln --exclude external/Plugins",
                "update Plugins.sln",
                "dotnet test external/Plugins/Plugins.sln",
                "pwsh b.ps1",
                "dotnet test -c Release --filter Category!=Tpm Root.sln",
                "dotnet build -c Release -warnaserror --no-incremental Plugins.sln",
                "dotnet format analyzers Plugins.sln --verify-no-changes",
                "dotnet format Plugins.sln --verify-no-changes",
            ],
            lines);
    }

    [Fact]
    public void ASubmoduleGetsOnlyTheListedVerbsAndItsUpdateExcludesNestedSubmodules()
    {
        Gitmodules("", ("libs/outer", "https://example.test/outer.git"), ("libs/copy", "https://example.test/outer.git"));
        Gitmodules("libs/outer", ("inner", "https://example.test/inner.git"));
        Folder("libs/outer/inner");
        Folder("libs/copy");
        Write("Root.sln");
        Write("libs/outer/Outer.sln");
        Write("libs/outer/package.json", "{ \"scripts\": { \"check\": \"a\", \"test\": \"b\" } }");
        Write("libs/outer/go.mod");

        var steps = GatePlanner.Plan(_root);

        Assert.Equal(["Root.sln", "--exclude", "libs/outer", "--exclude", "libs/outer/inner", "--exclude", "libs/copy"], steps[0].Arguments);
        Assert.Equal(["Outer.sln", "--exclude", "inner"], steps[1].Arguments);
        Assert.Equal(
            ["npm run test", "go build ./...", "go test ./..."],
            steps.Where(s => s.Name.StartsWith("libs/outer:", StringComparison.Ordinal) && s.Tool != "dotnet").Select(s => s.CommandText));
    }

    [Fact]
    public void ALiteRunPlansEachSubmodulesOwnLinesAndUpdate()
    {
        RootAndPlugins();
        Write("external/Plugins/P/P.csproj", "<Project />");

        var steps = LitePlanner.Plan(_root, ["external/Plugins/P/x.cs"]);

        Assert.Equal(
            ["dotnet build -c Debug -m:1 P/P.csproj", "update Root.sln --exclude external/Plugins", "update Plugins.sln", "verify after update"],
            steps.Select(s => s.Kind == GateStepKind.VerifyAfterUpdate ? s.Name : Line(s)));
        Assert.Equal(Path.Combine(_root, "external", "Plugins"), steps[0].WorkingDirectory);
    }

    [Fact]
    public void AProseOnlyLiteFileUsesTheDefaultLines()
    {
        Write("A/A.csproj", "<Project />");
        Write(".claude/reference/lite-gate.md", "# Lite gate\n\n```gate\ndotnet build x\n```\n");

        var step = Assert.Single(LitePlanner.Plan(_root, ["A/x.cs"]));

        Assert.Equal("dotnet build -c Debug -m:1 A/A.csproj", step.CommandText);
    }

    [Fact]
    public void AnIfChangedLineWithNoGlobsIsAnError() =>
        Assert.Throws<InvalidOperationException>(() => LiteGate.Parse("```lite\nif changed: echo x\n```\n"));

    [Fact]
    public void TwoSolutionSubmoduleGetsBuildAndTestButNoUpdate()
    {
        RootAndPlugins();
        File.WriteAllText(Path.Combine(_root, "external", "Plugins", "Second.sln"), string.Empty);
        var warnings = new List<string>();

        var steps = GatePlanner.Plan(_root, warnings);

        var submodule = steps.Where(s => s.Name.StartsWith("external/Plugins:", StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(submodule, s => s.Kind == GateStepKind.PackageUpdate);
        Assert.Contains(submodule, s => s.Name == "external/Plugins: dotnet build" && s.Arguments.Contains("Plugins.sln"));
        Assert.Contains(submodule, s => s.Name == "external/Plugins: dotnet test" && s.Arguments.Contains("Second.sln"));
        Assert.Contains(warnings, w => w.Contains("two solutions", StringComparison.OrdinalIgnoreCase));
    }
}
