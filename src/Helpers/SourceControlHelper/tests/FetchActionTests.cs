using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>fetch brings one branch from origin without touching the working tree.</summary>
public sealed class FetchActionTests
{
    [Fact]
    public void Fetch_PlansOneBranchFromOrigin()
    {
        var args = SourceControlService.BuildArguments("fetch", null, null, "wip");

        Assert.Equal(["fetch", "origin", "wip"], args);
    }

    [Fact]
    public void Fetch_NeedsABranch()
    {
        Assert.Throws<ArgumentException>(() => SourceControlService.BuildArguments("fetch", null, null, null));
    }
}
