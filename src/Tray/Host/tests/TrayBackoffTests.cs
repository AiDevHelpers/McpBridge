using AiDevHelpers.Host;
using Xunit;

namespace AiDevHelpers.Host.Tests;

public sealed class TrayBackoffTests
{
    [Fact]
    public void Schedule_Is5s15s60s5min()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), TrayBackoff.Next(1));
        Assert.Equal(TimeSpan.FromSeconds(15), TrayBackoff.Next(2));
        Assert.Equal(TimeSpan.FromSeconds(60), TrayBackoff.Next(3));
        Assert.Equal(TimeSpan.FromMinutes(5), TrayBackoff.Next(4));
    }

    [Fact]
    public void Schedule_CapsAt5min()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), TrayBackoff.Next(TrayBackoff.MaxFailures - 1));
    }

    [Fact]
    public void Next_AfterFiveFailures_ReturnsNullToGiveUp()
    {
        Assert.Null(TrayBackoff.Next(TrayBackoff.MaxFailures));
        Assert.Equal(5, TrayBackoff.MaxFailures);
    }

    [Fact]
    public void Next_ZeroFailures_ReturnsZero()
    {
        Assert.Equal(TimeSpan.Zero, TrayBackoff.Next(0));
    }

    [Fact]
    public void ARunThatStaysUpTenMinutes_ResetsTheCount()
    {
        Assert.Equal(0, TrayBackoff.FailuresAfterRun(3, TimeSpan.FromMinutes(10)));
        Assert.Equal(4, TrayBackoff.FailuresAfterRun(3, TimeSpan.FromMinutes(9)));
    }

    [Fact]
    public void McpSchedule_Unchanged()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), RestartBackoff.Next(1));
        Assert.Equal(RestartBackoff.MaxFailures, 8);
    }
}
