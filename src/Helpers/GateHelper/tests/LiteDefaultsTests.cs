using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class LiteDefaultsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-lite-defaults-tests", Guid.NewGuid().ToString("N"));

    public LiteDefaultsTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".claude", "reference"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void ChangedGoFileRunsGoBuildAndTestWithoutALiteBlock()
    {
        var steps = LitePlanner.Plan(_root, ["main.go"]);

        Assert.Contains(steps, s => s.Tool == "go" && s.Arguments.SequenceEqual(["build", "./..."]));
        Assert.Contains(steps, s => s.Tool == "go" && s.Arguments.SequenceEqual(["test", "./..."]));
    }

    [Fact]
    public void ChangedRustFileRunsCargoBuildAndTestWithoutALiteBlock()
    {
        var steps = LitePlanner.Plan(_root, ["src/lib.rs"]);

        Assert.Contains(steps, s => s.Tool == "cargo" && s.Arguments.SequenceEqual(["build"]));
        Assert.Contains(steps, s => s.Tool == "cargo" && s.Arguments.SequenceEqual(["test"]));
    }

    [Fact]
    public void ChangedFileOfAnotherStackRunsNoGoOrCargoStep()
    {
        var steps = LitePlanner.Plan(_root, ["notes.md"]);

        Assert.DoesNotContain(steps, s => s.Tool is "go" or "cargo");
    }
}
