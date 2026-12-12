using AiDevHelpers.Helpers.PackageHelper;
using Xunit;

namespace AiDevHelpers.Helpers.PackageHelper.Tests;

public sealed class EcosystemOutdatedTests
{
    private sealed class FakeCommands(int exit, string output) : ICommandRunner
    {
        public List<string> Calls { get; } = [];

        public Task<(int ExitCode, string Output)> RunAsync(string fileName, string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add($"{fileName} {string.Join(" ", arguments)}");
            return Task.FromResult((exit, output));
        }
    }

    [Fact]
    public async Task NpmOutdatedReadsEachPackageAndIgnoresTheOutdatedExitCode()
    {
        var runner = new FakeCommands(1, "{\"left-pad\":{\"current\":\"1.0.0\",\"wanted\":\"1.0.2\",\"latest\":\"2.0.0\"}}");

        var updates = await NpmOutdated.PlanAsync(runner, "web");

        var update = Assert.Single(updates);
        Assert.Equal("left-pad", update.Package);
        Assert.Equal("1.0.0", update.Current);
        Assert.Equal("2.0.0", update.Latest);
        Assert.Equal("npm outdated --json", runner.Calls[0]);
    }

    [Fact]
    public async Task NpmWithNothingOutdatedIsEmpty() =>
        Assert.Empty(await NpmOutdated.PlanAsync(new FakeCommands(0, "{}"), "web"));

    [Fact]
    public async Task PipOutdatedReadsTheLatestVersionOfEachPackage()
    {
        var runner = new FakeCommands(0, "[{\"name\":\"requests\",\"version\":\"2.31.0\",\"latest_version\":\"2.32.3\"}]");

        var update = Assert.Single(await PipOutdated.PlanAsync(runner, "tools"));

        Assert.Equal("requests", update.Package);
        Assert.Equal("2.32.3", update.Latest);
        Assert.Equal("pip list --outdated --format json", runner.Calls[0]);
    }

    [Fact]
    public async Task AFailedToolIsListedInTheReportWhileTheOthersStillRun()
    {
        var root = Path.Combine(Path.GetTempPath(), "outdated-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "web"));
        Directory.CreateDirectory(Path.Combine(root, "tools"));
        File.WriteAllText(Path.Combine(root, "web", "package.json"), "{}");
        File.WriteAllText(Path.Combine(root, "tools", "requirements.txt"), "requests==2.31.0\n");
        try
        {
            var commands = new SplitCommands();
            var report = await OutdatedReportBuilder.BuildAsync(root, new NoDotNet(), commands, new NoSupport());

            Assert.Empty(report.Npm);
            Assert.Single(report.Pip);
            Assert.Contains(report.Errors, e => e.Contains("npm ERR! no network"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class SplitCommands : ICommandRunner
    {
        public Task<(int ExitCode, string Output)> RunAsync(string fileName, string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(fileName == "npm" ? (1, "npm ERR! no network") : (0, "[{\"name\":\"requests\",\"version\":\"2.31.0\",\"latest_version\":\"2.32.3\"}]"));
    }

    private sealed class NoDotNet : IPackageRunner
    {
        public Task<(int ExitCode, string Output)> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult((0, "{}"));
    }

    private sealed class NoSupport : IPackageSupport
    {
        public Task<IReadOnlyList<string>> FrameworksAsync(string id, string version, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
    }

    [Fact]
    public async Task AFailedNpmRunIsReportedNotSilent()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => NpmOutdated.PlanAsync(new FakeCommands(1, "npm ERR! no network"), "web"));

        Assert.Contains("no network", error.Message);
    }
}
