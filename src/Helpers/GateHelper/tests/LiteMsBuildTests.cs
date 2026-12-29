using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class LiteMsBuildTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-msbuild-tests", Guid.NewGuid().ToString("N"));

    public LiteMsBuildTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".claude", "reference"));
        Directory.CreateDirectory(Path.Combine(_root, "App"));
        File.WriteAllText(Path.Combine(_root, "App", "App.csproj"), "<Project />");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Block(params string[] lines) =>
        File.WriteAllText(Path.Combine(_root, ".claude", "reference", "lite-gate.md"), "```lite\n" + string.Join("\n", lines) + "\n```\n");

    [Fact]
    public void VswhereOutputGivesTheFirstMsBuildPath()
    {
        var found = LitePlanner.MsBuildFromVswhere("\r\nC:\\VS\\MSBuild\\Current\\Bin\\MSBuild.exe\r\n");

        Assert.Equal("C:\\VS\\MSBuild\\Current\\Bin\\MSBuild.exe", found);
    }

    [Fact]
    public void EmptyVswhereOutputGivesNothing()
    {
        Assert.Null(LitePlanner.MsBuildFromVswhere(string.Empty));
    }

    [Fact]
    public void MsBuildLineWithoutMsBuildIsAPlanError()
    {
        Block("foreach project {msbuild} -restore {project}");

        Assert.Throws<InvalidOperationException>(() => LitePlanner.Plan(_root, ["App/Program.cs"]));
    }

    [Fact]
    public void MsBuildPlaceholderBecomesTheToolPath()
    {
        Block("foreach project {msbuild} -restore -m:1 {project}");

        var step = Assert.Single(LitePlanner.Plan(_root, ["App/Program.cs"], msbuild: "C:\\VS\\MSBuild.exe"));

        Assert.Equal("C:\\VS\\MSBuild.exe", step.Tool);
        Assert.Equal(GateStepKind.Command, step.Kind);
    }

    [Fact]
    public void ReferenceWithoutMsBuildNeedsNoMsBuild()
    {
        Block("foreach project dotnet build {project}");

        var steps = LitePlanner.Plan(_root, ["App/Program.cs"]);

        Assert.Single(steps);
    }
}
