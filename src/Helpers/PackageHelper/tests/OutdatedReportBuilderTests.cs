using Xunit;

namespace AiDevHelpers.Helpers.PackageHelper.Tests;

/// <summary>Package checks over a repo: a failing solution falls back to its projects, and vulnerable packages are reported.</summary>
public sealed class OutdatedReportBuilderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "outdated-" + Guid.NewGuid().ToString("N"));

    public OutdatedReportBuilderTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "a"));
        File.WriteAllText(Path.Combine(_root, "App.slnx"), "<Solution />");
        File.WriteAllText(Path.Combine(_root, "a", "A.csproj"), "<Project />");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private const string OutdatedJson =
        "{\"version\":1,\"problems\":[],\"projects\":[{\"path\":\"a/A.csproj\",\"frameworks\":[{\"framework\":\"net10.0\"," +
        "\"topLevelPackages\":[{\"id\":\"System.Text.Json\",\"requestedVersion\":\"10.0.16\",\"resolvedVersion\":\"10.0.16\",\"latestVersion\":\"10.0.16\"}]}]}]}";

    private const string VulnerableJson =
        "{\"version\":1,\"problems\":[],\"projects\":[{\"path\":\"a/A.csproj\",\"frameworks\":[{\"framework\":\"net10.0\"," +
        "\"topLevelPackages\":[{\"id\":\"System.Text.Json\",\"requestedVersion\":\"10.0.10\",\"resolvedVersion\":\"10.0.10\"," +
        "\"vulnerabilities\":[{\"severity\":\"High\",\"url\":\"https://github.com/advisories/GHSA-jhxf-6qff-p2jg\"}]}]}]}]}";

    /// <summary>A solution that holds a non-PackageReference project (an .esproj) makes dotnet list fail for the whole solution.</summary>
    private sealed class SolutionFails : IPackageRunner
    {
        public List<string> Calls { get; } = [];

        public Task<(int ExitCode, string Output)> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add(string.Join(' ', arguments));
            if (arguments[1] == "App.slnx")
            {
                return Task.FromResult((1, "error: project list failed for an .esproj"));
            }

            var json = arguments.Contains("--vulnerable") ? VulnerableJson : OutdatedJson;
            return Task.FromResult((0, json));
        }
    }

    private sealed class NoSupport : IPackageSupport
    {
        public Task<IReadOnlyList<string>> FrameworksAsync(string id, string version, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
    }

    [Fact]
    public async Task AFailingSolutionFallsBackToEachProjectAndReportsNoError()
    {
        var runner = new SolutionFails();

        var report = await OutdatedReportBuilder.BuildAsync(_root, runner, null!, new NoSupport());

        Assert.Empty(report.Errors);
        Assert.Contains(runner.Calls, c => c.Contains("A.csproj", StringComparison.Ordinal) && c.Contains("--outdated", StringComparison.Ordinal));
    }

    [Fact]
    public async Task VulnerablePackagesAreReportedWithTheirSeverityAndAdvisory()
    {
        var report = await OutdatedReportBuilder.BuildAsync(_root, new SolutionFails(), null!, new NoSupport());

        var line = Assert.Single(report.Vulnerable);
        Assert.Contains("System.Text.Json", line, StringComparison.Ordinal);
        Assert.Contains("10.0.10", line, StringComparison.Ordinal);
        Assert.Contains("High", line, StringComparison.Ordinal);
        Assert.Contains("GHSA-jhxf-6qff-p2jg", line, StringComparison.Ordinal);
    }
}
