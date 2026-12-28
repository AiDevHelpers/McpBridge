using AiDevHelpers.Common.Logon;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class StartupPlanTests
{
    [Theory]
    [InlineData(StartupMode.Open)]
    [InlineData(StartupMode.Minimized)]
    public void UnsetTrayValuePlansSignInHidden(StartupMode saved)
    {
        var plan = StartupPlan.For(saved, new LogonRead(LogonReadKind.Absent));

        Assert.Equal(StartupMode.SignIn, plan.Mode);
        Assert.Equal(StartupShow.Hidden, plan.Show);
    }

    [Fact]
    public void UnsetAndWrongTypeTrayValuePlansSignInHidden()
    {
        var plan = StartupPlan.For(StartupMode.Open, new LogonRead(LogonReadKind.WrongType));

        Assert.Equal(StartupMode.SignIn, plan.Mode);
        Assert.Equal(StartupShow.Hidden, plan.Show);
    }

    [Fact]
    public void SavedSignInWithTrayZeroStaysSignInHidden()
    {
        var plan = StartupPlan.For(StartupMode.SignIn, new LogonRead(LogonReadKind.Dword, 0));

        Assert.Equal(StartupMode.SignIn, plan.Mode);
        Assert.Equal(StartupShow.Hidden, plan.Show);
    }

    [Fact]
    public void SavedOpenWithTrayOnePlansOpenShown()
    {
        var plan = StartupPlan.For(StartupMode.Open, new LogonRead(LogonReadKind.Dword, 1));

        Assert.Equal(StartupMode.Open, plan.Mode);
        Assert.Equal(StartupShow.Normal, plan.Show);
    }

    [Fact]
    public void SavedMinimizedPlansShownMinimized()
    {
        var plan = StartupPlan.For(StartupMode.Minimized, new LogonRead(LogonReadKind.Dword, 1));

        Assert.Equal(StartupMode.Minimized, plan.Mode);
        Assert.Equal(StartupShow.Minimized, plan.Show);
    }

    [Fact]
    public void SavedTrayPlansHidden()
    {
        var plan = StartupPlan.For(StartupMode.Tray, new LogonRead(LogonReadKind.Dword, 1));

        Assert.Equal(StartupMode.Tray, plan.Mode);
        Assert.Equal(StartupShow.Hidden, plan.Show);
    }

    [Fact]
    public void UnreadableTrayValueKeepsTheSavedMode()
    {
        var plan = StartupPlan.For(StartupMode.Open, new LogonRead(LogonReadKind.Unreadable));

        Assert.Equal(StartupMode.Open, plan.Mode);
        Assert.Equal(StartupShow.Normal, plan.Show);
    }
}
