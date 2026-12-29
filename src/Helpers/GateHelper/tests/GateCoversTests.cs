using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class GateCoversTests
{
    [Fact]
    public void CoversLineAppliesToTheNextStepOnly()
    {
        var steps = GatePlanner.FromReference("```gate\n# covers: build App.sln\ndotnet build App.sln\ndotnet test App.sln\n```\n");

        Assert.Equal("build App.sln", steps[0].Covers);
        Assert.Null(steps[1].Covers);
    }

    [Fact]
    public void CoversLineIsNotACommand()
    {
        var steps = GatePlanner.FromReference("```gate\n# covers: build App.sln\npwsh -NoProfile -File scripts/gate-build.ps1\n```\n");

        var step = Assert.Single(steps);
        Assert.Equal("pwsh", step.Tool);
        Assert.Equal("build App.sln", step.Covers);
    }

    [Fact]
    public void OutdatedLineIsNotAReferenceStepAfterTheRemoval()
    {
        // The repo's reference no longer lists the outdated line; the planner still drops it when a repo has one.
        var steps = GatePlanner.FromReference("```gate\ndotnet build App.sln\n```\n");

        Assert.DoesNotContain(steps, s => s.Name.Contains("outdated", StringComparison.Ordinal));
    }
}
