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
