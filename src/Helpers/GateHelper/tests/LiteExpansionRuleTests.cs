using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class LiteExpansionRuleTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "lite rules root");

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
