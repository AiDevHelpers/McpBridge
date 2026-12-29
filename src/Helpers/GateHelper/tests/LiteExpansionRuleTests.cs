using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class LiteExpansionRuleTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "lite rules root");

    private static string RepoRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "AiDevHelpers.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("The repo root was not found.");
    }

    private const string Installer = "src/Installers/Vs2026/Installer/P/";
    private const string Core = "src/Installers/VsCode/Core/AiDevTools.VsCode.Core";

    private static List<string> Committed(string[] changed, string[] projects, string[] affected)
    {
        var lines = LiteGate.Parse(File.ReadAllText(Path.Combine(RepoRoot(), ".claude", "reference", "lite-gate.md")));
        string[] files = [.. changed, .. projects, Core + "/package.json"];
        return LitePlanner.Expand(lines, Root, changed, projects, p => p.EndsWith(".json", StringComparison.Ordinal)
                ? "{ \"scripts\": { \"build\": \"a\", \"lint\": \"b\", \"test\": \"c\" } }"
                : string.Empty, affected, files, "MSBuild.exe")
            .Select(s => s.Kind == GateStepKind.Tool ? s.Tool : s.CommandText)
            .ToList();
    }

    [Fact]
    public void TheCommittedBlockForACoreOnlyChangeRunsOnlyTheCoreNpmLines() =>
        Assert.Equal(
            ["lint_check", "project_audit", $"npm --prefix {Core} run build", $"npm --prefix {Core} run lint", $"npm --prefix {Core} run test"],
            Committed([Core + "/src/a.ts"], [], []));

    [Fact]
    public void TheCommittedBlockBuildsAnInstallerChangeWithMsBuildOnly() =>
        Assert.Equal(
            ["resx_check", "lint_check", "string_scan", "project_audit", $"MSBuild.exe -restore -m:1 -p:Configuration=Debug {Installer}P.csproj"],
            Committed([Installer + "A.cs"], [Installer + "P.csproj"], []));

    [Fact]
    public void TheCommittedBlockForAMixedChangeBuildsBothKindsAndRunsTheAffectedTest() =>
        Assert.Equal(
            [
                "resx_check", "lint_check", "string_scan", "string_scan", "project_audit",
                $"MSBuild.exe -restore -m:1 -p:Configuration=Debug {Installer}P.csproj",
                "dotnet build -c Debug -m:1 -p:SkipNpm=true src/A/A.csproj",
                "dotnet test -c Debug --filter Category!=Tpm tests/T.Tests.csproj",
            ],
            Committed([Installer + "A.cs", "src/A/x.cs"], [Installer + "P.csproj", "src/A/A.csproj"], ["tests/T.Tests.csproj"]));

    [Fact]
    public void ATsconfigOnlyChangeInCoreRunsTheCoreBuildLine() =>
        Assert.Contains($"npm --prefix {Core} run build", Committed([Core + "/tsconfig.json"], [], []));

    [Fact]
    public void AnInstallerTestProjectGetsOnlyThePathLines() =>
        Assert.Equal(
            [
                "resx_check", "lint_check", "project_audit",
                $"MSBuild.exe -restore -m:1 -p:Configuration=Debug {Installer}P.Tests.csproj",
                $"dotnet test -c Debug --no-build --filter Category!=Tpm {Installer}P.Tests.csproj",
            ],
            Committed([Installer + "Strings.resx"], [Installer + "P.Tests.csproj"], []).Where(s => s != "localization_sync_check"));

    [Fact]
    public void TheCommittedBlockRunsThePluginGateForAPinMove() =>
        Assert.Equal(
            ["lint_check", "project_audit", "pwsh -NoProfile -File scripts/gate-plugins.ps1"],
            Committed(["external/Plugins"], [], []));

    [Fact]
    public void TheRepoRulesFileIsTrackedAndNotIgnored()
    {
        static int Git(params string[] args)
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", args)
            {
                WorkingDirectory = RepoRoot(),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            process.WaitForExit();
            return process.ExitCode;
        }

        Assert.Equal(1, Git("check-ignore", "--no-index", "-q", ".aidevhelpers/repo-rules.json"));
        Assert.Equal(0, Git("ls-files", "--error-unmatch", ".aidevhelpers/repo-rules.json"));
    }

    private static IReadOnlyList<GateStep> Expand(string block, string[] changed, string[] files, string[]? excluded = null) =>
        LitePlanner.Expand(
            LiteGate.Parse("```lite\n" + block + "\n```\n"),
            Root,
            changed,
            files.Where(f => f.EndsWith(".csproj", StringComparison.Ordinal)).ToList(),
            _ => string.Empty,
            [],
            files,
            excluded: excluded);

    private static List<string> Lines(IReadOnlyList<GateStep> steps) => steps.Select(s => s.Name).ToList();

    [Fact]
    public void ADeletedFileGivesNoFileStepButSelectsItsProject()
    {
        var steps = Expand(
            "foreach file include=*.cs tool: string_scan path={file}\nforeach project dotnet build {project}",
            ["app/Gone.cs"],
            ["app/App.csproj"]);

        Assert.Equal(["dotnet build app/App.csproj"], Lines(steps));
    }

    [Fact]
    public void ToolArgumentsAreAbsoluteAndCommandArgumentsStayRelative()
    {
        var steps = Expand(
            "foreach file include=*.cs tool: string_scan path={file}\nforeach project tool: localization_sync_check root={projectdir}\nforeach project dotnet build {project}",
            ["app/A.cs"],
            ["app/App.csproj", "app/A.cs"]);

        Assert.Equal(["path=" + Path.Combine(Root, "app", "A.cs")], steps[0].Arguments);
        Assert.Equal(["root=" + Path.Combine(Root, "app")], steps[1].Arguments);
        Assert.Equal(["build", "app/App.csproj"], steps[2].Arguments);
    }

    [Fact]
    public void ARootLevelProjectHasTheDotFolderAndMatchesHas()
    {
        var steps = Expand(
            "foreach project has=Strings.*.resx echo {projectdir}",
            ["A.cs"],
            ["App.csproj", "A.cs", "Resources/Strings.de.resx"]);

        Assert.Equal(["echo ."], Lines(steps));
    }

    [Fact]
    public void RootForeachLinesLeaveOutSubmodulePathsButConditionsSeeThem()
    {
        var steps = Expand(
            "foreach file include=*.cs echo {file}\nforeach project dotnet build {project}\nif changed external/** : echo fired".Replace(" : ", ": ", StringComparison.Ordinal),
            ["external/Plugins/P.cs"],
            ["external/Plugins/Plugins.csproj", "external/Plugins/P.cs"],
            excluded: ["external/Plugins"]);

        Assert.Equal(["echo fired"], Lines(steps));
    }

    private const string NpmBlock =
        "if changed *.ts,package.json: npm --prefix web/core run lint\n" +
        "if changed *.ts,package.json: npm --prefix web/core run test\n" +
        "if changed *.ts,package.json: npm --prefix web/app run test";

    private static IReadOnlyList<GateStep> ExpandNpm(params string[] changed) =>
        LitePlanner.Expand(
            LiteGate.Parse("```lite\n" + NpmBlock + "\n```\n"),
            Root,
            changed,
            [],
            p => p == "web/core/package.json" ? "{\"scripts\":{\"test\":\"x\"}}" : "{\"scripts\":{\"test\":\"y\",\"lint\":\"z\"}}",
            [],
            ["web/core/package.json", "web/app/package.json", "web/core/a.ts", "tools/b.ts"]);

    [Fact]
    public void AnNpmLineRunsOnlyForTheOwningPackageAndOnlyForScriptsItHas() =>
        Assert.Equal(["npm --prefix web/core run test"], Lines(ExpandNpm("web/core/a.ts")));

    [Fact]
    public void AScriptFileOutsideEveryPackageRunsNoNpmLine() => Assert.Empty(ExpandNpm("tools/b.ts"));

    [Fact]
    public void APathLineClaimsItsProjectsFromTheUnfilteredDotnetLines()
    {
        const string block =
            "foreach project path=inst msbuild -restore {project}\n" +
            "foreach project dotnet build {project}\n" +
            "foreach project has=Strings.*.resx tool: localization_sync_check root={projectdir}";

        var steps = Expand(block, ["inst/A.cs", "app/B.cs"], ["inst/Inst.csproj", "app/App.csproj", "inst/Strings.de.resx", "inst/A.cs", "app/B.cs"]);

        Assert.Equal(
            ["msbuild -restore inst/Inst.csproj", "dotnet build app/App.csproj", "localization_sync_check root=" + Path.Combine(Root, "inst")],
            Lines(steps));
    }
}
