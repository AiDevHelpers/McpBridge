using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class GateSolutionSelectorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-selector-tests", Guid.NewGuid().ToString("N"));

    public GateSolutionSelectorTests()
    {
        Write("A.sln", string.Empty);
        Write("B.sln", string.Empty);
    }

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

    private void OptOut() => Write(".aidevhelpers/repo-rules.json", "{ \"packageUpdates\": false }");

    private void Reference() => Write(".claude/reference/full-gate.md", "```gate\ndotnet build A.sln\n```\n");

    [Fact]
    public void TwoSolutionsWithoutAReferenceOrOptOutIsAnError() =>
        Assert.Throws<InvalidOperationException>(() => GatePlanner.Plan(_root));

    [Fact]
    public void AnExplicitReferenceRunsWithoutAnUpdateAndSaysSo()
    {
        Reference();
        var warnings = new List<string>();

        var steps = GatePlanner.Plan(_root, warnings);

        Assert.Equal(["dotnet build A.sln"], steps.Select(s => s.CommandText));
        Assert.Contains(warnings, w => w.Contains("two solutions", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AnOptOutBuildsEachSolutionAndPlansNoUpdate()
    {
        OptOut();

        var steps = GatePlanner.Plan(_root);

        Assert.DoesNotContain(steps, s => s.Kind == GateStepKind.PackageUpdate);
        Assert.Contains(steps, s => s.Name == "dotnet build" && s.Arguments.Contains("A.sln"));
        Assert.Contains(steps, s => s.Name == "dotnet test" && s.Arguments.Contains("B.sln"));
    }

    [Fact]
    public void AnOptOutWithAnExplicitReferenceAndTwoSolutionsDoesNotThrow()
    {
        OptOut();
        Reference();

        Assert.Single(GatePlanner.Plan(_root));
    }

    [Fact]
    public void ALiteOptOutWithTwoSolutionsDoesNotThrow()
    {
        OptOut();

        Assert.DoesNotContain(LitePlanner.Plan(_root, []), s => s.Kind == GateStepKind.PackageUpdate);
    }
}
