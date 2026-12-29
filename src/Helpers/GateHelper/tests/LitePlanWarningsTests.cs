using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class LitePlanWarningsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-lite-warning-tests", Guid.NewGuid().ToString("N"));

    public LitePlanWarningsTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".claude", "reference"));
        Directory.CreateDirectory(Path.Combine(_root, "Lib"));
        Directory.CreateDirectory(Path.Combine(_root, "Lib.Tests"));
        File.WriteAllText(Path.Combine(_root, "Lib", "Lib.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(_root, "Lib.Tests", "Lib.Tests.csproj"), "<Project><ItemGroup><PackageReference Include=\"xunit\" /></ItemGroup></Project>");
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
    public void UnownedChangedFileIsReportedAndIgnored()
    {
        Block("foreach project dotnet build {project}");
        var warnings = new List<string>();

        var steps = LitePlanner.Plan(_root, ["README.md", "Lib/Program.cs"], warnings: warnings);

        Assert.Contains(warnings, w => w.Contains("README.md", StringComparison.Ordinal));
        Assert.Single(steps);
    }

    [Fact]
    public void TestOnlyChangeRunsItsTestProjectOnce()
    {
        Block("foreach test-project dotnet test {project}");

        var steps = LitePlanner.Plan(_root, ["Lib.Tests/UnitTests.cs"]);

        var step = Assert.Single(steps);
        Assert.Contains(step.Arguments, a => a.Contains("Lib.Tests", StringComparison.Ordinal));
    }

    [Fact]
    public void SourceChangeRunsItsTestProjectWhenTheProviderReturnsIt()
    {
        Block("foreach test-project dotnet test {project}");

        var steps = LitePlanner.Plan(_root, ["Lib/Program.cs"], ["Lib.Tests/Lib.Tests.csproj"]);

        var step = Assert.Single(steps);
        Assert.Contains(step.Arguments, a => a.Contains("Lib.Tests", StringComparison.Ordinal));
    }
}
