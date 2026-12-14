using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class SimpleModelServerStatusTests
{
    [Fact]
    public void NoReportedVersionIsMissing()
    {
        Assert.Equal(SimpleModelServerState.Missing, SimpleModelServerStatus.Evaluate(null, "0.1.0"));
    }

    [Theory]
    [InlineData("0.0.9")]
    [InlineData("0.0.0")]
    public void VersionBelowMinimumIsOutdated(string reported)
    {
        Assert.Equal(SimpleModelServerState.Outdated, SimpleModelServerStatus.Evaluate(reported, "0.1.0"));
    }

    [Theory]
    [InlineData("0.1.0")]
    [InlineData("v0.1.0")]
    [InlineData("0.1.1")]
    [InlineData("1.0.0")]
    [InlineData("0.1.0-pre")]
    public void VersionAtOrAboveMinimumIsCurrent(string reported)
    {
        Assert.Equal(SimpleModelServerState.Current, SimpleModelServerStatus.Evaluate(reported, "0.1.0"));
    }

    [Fact]
    public void TheShippedMinimumMakesTheFirstReleaseOutdated()
    {
        // 0.1.0 is the release before the minimum was raised, so an install of it must offer an upgrade.
        Assert.Equal(SimpleModelServerState.Outdated, SimpleModelServerStatus.Evaluate("0.1.0", SimpleModelServerStatus.MinimumVersion));
        Assert.Equal(SimpleModelServerState.Current, SimpleModelServerStatus.Evaluate("0.1.1", SimpleModelServerStatus.MinimumVersion));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-version")]
    public void UnparseableVersionIsOutdated(string reported)
    {
        Assert.Equal(SimpleModelServerState.Outdated, SimpleModelServerStatus.Evaluate(reported, "0.1.0"));
    }
}
