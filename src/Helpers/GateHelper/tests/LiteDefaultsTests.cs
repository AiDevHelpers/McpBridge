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

    private void Marker(string relative, string text = "")
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Theory]
    [InlineData("web/package.json", "web/src/a.ts", "npm run build|npm run lint|npm run test")]
    [InlineData("py/pyproject.toml", "py/a.py", "pytest")]
    [InlineData("g/go.mod", "g/a/b.go", "go build ./...|go test ./...")]
    [InlineData("r/Cargo.toml", "r/src/lib.rs", "cargo build|cargo test")]
    public void DefaultLinesRunInTheOwningFolder(string marker, string changed, string expected)
    {
        Marker(marker, "{ \"scripts\": { \"build\": \"a\", \"lint\": \"b\", \"test\": \"c\" } }");

        var steps = LitePlanner.Plan(_root, [changed]);

        Assert.Equal(expected.Split('|'), steps.Select(s => s.CommandText));
        Assert.All(steps, s => Assert.Equal(Path.Combine(_root, marker.Split('/')[0]), s.WorkingDirectory));
        Assert.Empty(LitePlanner.Plan(_root, ["notes.md"]));
    }

    [Fact]
    public void AMixedStackRunsDotnetThenNpmPipGoCargoThenTheUpdate()
    {
        Marker("App.slnx");
        Marker("A/A.csproj", "<Project />");
        Marker("package.json", "{ \"scripts\": { \"test\": \"c\" } }");
        Marker("pyproject.toml");
        Marker("go.mod");
        Marker("Cargo.toml");

        var steps = LitePlanner.Plan(_root, ["A/x.cs", "a.ts", "a.py", "a.go", "a.rs"]);

        Assert.Equal(
            [
                "dotnet build -c Debug -m:1 A/A.csproj", "npm run test", "pytest", "go build ./...", "go test ./...", "cargo build", "cargo test",
            ],
            steps.Where(s => s.Kind == GateStepKind.Command).Select(s => s.CommandText));
        Assert.Equal([GateStepKind.PackageUpdate, GateStepKind.VerifyAfterUpdate], steps.TakeLast(2).Select(s => s.Kind));
    }

    [Fact]
    public void ADefaultNpmFolderWithoutALintScriptGetsNoLintLine()
    {
        Marker("package.json", "{ \"scripts\": { \"test\": \"c\" } }");

        var step = Assert.Single(LitePlanner.Plan(_root, ["tsconfig.json"]));

        Assert.Equal("npm run test", step.CommandText);
        Assert.Null(step.WorkingDirectory);
    }

    [Fact]
    public void ChangedGoFileRunsGoBuildAndTestWithoutALiteBlock()
    {
        Marker("go.mod");
        var steps = LitePlanner.Plan(_root, ["main.go"]);

        Assert.Contains(steps, s => s.Tool == "go" && s.Arguments.SequenceEqual(["build", "./..."]));
        Assert.Contains(steps, s => s.Tool == "go" && s.Arguments.SequenceEqual(["test", "./..."]));
    }

    [Fact]
    public void ChangedRustFileRunsCargoBuildAndTestWithoutALiteBlock()
    {
        Marker("Cargo.toml");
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
