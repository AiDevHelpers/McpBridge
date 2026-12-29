using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class GateVerifyTests
{
    private sealed class CountingRunner : IGateRunner
    {
        public List<string> Ran { get; } = [];

        public Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
        {
            Ran.Add(step.Name);
            return Task.FromResult((0, string.Empty));
        }
    }

    private sealed class FixedUpdater(PackageApplyResult result, params string[] ids) : IPackageUpdater
    {
        public Task<IReadOnlyList<string>> PlanAsync(GateStep step, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(ids);

        public Task<PackageApplyResult> ApplyAsync(GateStep step, string packageId, CancellationToken ct = default) => Task.FromResult(result);
    }

    private sealed class NoopCommitter : ICommitter
    {
        public Task CommitPackageAsync(GateStep step, string packageId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FixedToolRunner(string reply) : IGateToolRunner
    {
        public List<string> Folders { get; } = [];

        public Task<string> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
        {
            Folders.Add(workingDirectory);
            return Task.FromResult(reply);
        }
    }

    [Theory]
    [InlineData("lint_check", "{\"ok\":false}", false)]
    [InlineData("lint_check", "{\"ok\":true,\"findings\":[{\"Severity\":\"error\"}]}", false)]
    [InlineData("lint_check", "{\"ok\":true,\"findings\":[{\"Severity\":\"warning\"}]}", true)]
    [InlineData("project_audit", "{\"ok\":true,\"findings\":[{\"severity\":\"error\"}]}", false)]
    [InlineData("resx_check", "{\"ok\":true,\"findings\":[{\"Kind\":\"missing\"}]}", false)]
    [InlineData("resx_check", "{\"ok\":true,\"findings\":[{\"Kind\":\"unused\"}]}", true)]
    [InlineData("localization_sync_check", "{\"ok\":true,\"findings\":[{\"kind\":\"placeholder-mismatch\"}]}", false)]
    [InlineData("localization_sync_check", "{\"ok\":true,\"findings\":[{\"kind\":\"missing\"}]}", false)]
    [InlineData("localization_sync_check", "{\"ok\":true,\"findings\":[{\"kind\":\"extra\"}]}", true)]
    [InlineData("string_scan", "{\"ok\":true,\"findings\":[{\"Literal\":\"x\"}]}", true)]
    [InlineData("run_tests", "{\"ok\":true,\"passed\":false}", false)]
    [InlineData("run_tests", "{\"ok\":true,\"summary\":{\"failed\":1}}", false)]
    [InlineData("run_tests", "{\"ok\":true,\"summary\":{\"failed\":0}}", true)]
    [InlineData("test_affected", "{\"ok\":true,\"count\":3}", true)]
    [InlineData("test_affected", "{\"ok\":false}", false)]
    [InlineData("lint_check", "not json", false)]
    public async Task AToolStepPassesOrFailsByItsReply(string tool, string reply, bool passes)
    {
        var step = new GateStep(tool, tool, [], Kind: GateStepKind.Tool, WorkingDirectory: "sub");
        var toolRunner = new FixedToolRunner(reply);

        var results = await GateRunner.RunAsync([step], ".", new CountingRunner(), toolRunner: toolRunner);

        Assert.Equal(passes, results[0].Passed);
        Assert.Equal(["sub"], toolRunner.Folders);
    }

    [Fact]
    public async Task OneQuotedCommandTextFeedsThePropertyAndTheResult()
    {
        var step = new GateStep("build", @"C:\Program Files\MSBuild.exe", ["-m:1", @"a b\App.csproj"]);

        var results = await GateRunner.RunAsync([step], ".", new CountingRunner());

        const string Expected = "\"C:\\Program Files\\MSBuild.exe\" -m:1 \"a b\\App.csproj\"";
        Assert.Equal(Expected, step.CommandText);
        Assert.Equal(Expected, results[0].Command);
    }

    private static GateStep Update() => new("dotnet package update", "dotnet", ["App.sln"], Kind: GateStepKind.PackageUpdate);

    private static GateStep Verify() => new("verify", "verify", [], Kind: GateStepKind.VerifyAfterUpdate);

    [Fact]
    public async Task NothingAppliedMeansTheVerifyStepRunsNothing()
    {
        var runner = new CountingRunner();

        var results = await GateRunner.RunAsync([Update(), Verify()], ".", runner, updater: new FixedUpdater(PackageApplyResult.Skipped, "Pkg.A"), committer: new NoopCommitter(), expandVerify: _ => [new GateStep("expanded", "dotnet", ["build"])]);

        Assert.Empty(runner.Ran);
        Assert.True(results[^1].Passed);
    }

    [Fact]
    public async Task AppliedPackageExpandsTheVerifyStepIntoItsCommands()
    {
        var runner = new CountingRunner();
        var seen = new List<string>();

        var results = await GateRunner.RunAsync(
            [Update(), Verify()],
            ".",
            runner,
            updater: new FixedUpdater(PackageApplyResult.Applied, "Pkg.A"),
            committer: new NoopCommitter(),
            expandVerify: applied =>
            {
                seen.AddRange(applied);
                return [new GateStep("expanded build", "dotnet", ["build"])];
            });

        Assert.Equal(["Pkg.A"], seen);
        Assert.Equal(["expanded build"], runner.Ran);
        Assert.All(results, r => Assert.True(r.Passed));
    }

    [Fact]
    public async Task AppliedPackageWithoutAnExpanderFailsTheVerifyStep()
    {
        var runner = new CountingRunner();

        var results = await GateRunner.RunAsync(
            [Update(), Verify()],
            ".",
            runner,
            updater: new FixedUpdater(PackageApplyResult.Applied, "Pkg.A"),
            committer: new NoopCommitter());

        Assert.False(results[^1].Passed);
        Assert.Empty(runner.Ran);
    }
}
