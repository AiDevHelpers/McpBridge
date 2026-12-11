using AiDevHelpers.Common.Progress;
using AiDevHelpers.MCP.Core;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class ProgressReporterTests
{
    [Fact]
    public void EffectiveStallUsesTheConfiguredDefaultWhenTheCallerGivesNone()
    {
        Assert.Equal(300, ProgressReporter.EffectiveStallSeconds(null, 300));
    }

    [Fact]
    public void EffectiveStallPrefersTheCallerValue()
    {
        Assert.Equal(45, ProgressReporter.EffectiveStallSeconds(45, 300));
    }

    [Fact]
    public void DefaultTimingIsAccepted()
    {
        Assert.Null(ProgressReporter.Validate(null, null));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(301)]
    public void IntervalOutsideRangeIsRefused(int seconds)
    {
        Assert.NotNull(ProgressReporter.Validate(seconds, null));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(3601)]
    public void StallOutsideRangeIsRefused(int seconds)
    {
        Assert.NotNull(ProgressReporter.Validate(null, seconds));
    }

    [Fact]
    public void DescribeNamesTheItemAndElapsedTime()
    {
        var note = new ProgressNote("build", "Core", TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(3), false);

        Assert.Equal("build: Core, 45 s elapsed", ProgressReporter.Describe(note));
    }

    [Fact]
    public void DescribeSaysWhenTheStepIsStalled()
    {
        var note = new ProgressNote("build", null, TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(75), true);

        Assert.Equal("build, 90 s elapsed; no activity for 75 s (stalled)", ProgressReporter.Describe(note));
    }

    [Fact(Timeout = 60000)]
    public async Task WithoutATokenTheWorkRunsUnchanged()
    {
        var result = await ProgressReporter.RunAsync<string>(null, "build", null, null, () => Task.FromResult("done"));

        Assert.Equal("done", result);
    }
}

