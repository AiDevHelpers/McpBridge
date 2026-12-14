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
    public void AnInstalledVersionBehindTheLatestReleaseIsOutdated()
    {
        Assert.Equal(SimpleModelServerState.Outdated, SimpleModelServerStatus.Evaluate("0.1.0", "0.1.1"));
        Assert.Equal(SimpleModelServerState.Current, SimpleModelServerStatus.Evaluate("0.1.1", "0.1.1"));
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
