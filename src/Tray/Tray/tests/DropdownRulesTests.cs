using AiDevHelpers.Common.Logon;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class DropdownRulesTests
{
    [Theory]
    [InlineData(StartupMode.Open)]
    [InlineData(StartupMode.Minimized)]
    [InlineData(StartupMode.Tray)]
    [InlineData(StartupMode.SignIn)]
    public void UnsetTrayValueStartsOnSignInForEverySavedMode(StartupMode saved)
    {
        Assert.Equal(StartupMode.SignIn, DropdownRules.InitialChoice(saved, new LogonRead(LogonReadKind.Absent)));
        Assert.Equal(StartupMode.SignIn, DropdownRules.InitialChoice(saved, new LogonRead(LogonReadKind.WrongType)));
    }

    [Theory]
    [InlineData(StartupMode.Open)]
    [InlineData(StartupMode.Minimized)]
    [InlineData(StartupMode.Tray)]
    [InlineData(StartupMode.SignIn)]
    public void TrayValueZeroOrOneKeepsTheSavedMode(StartupMode saved)
    {
        Assert.Equal(saved, DropdownRules.InitialChoice(saved, new LogonRead(LogonReadKind.Dword, 0)));
        Assert.Equal(saved, DropdownRules.InitialChoice(saved, new LogonRead(LogonReadKind.Dword, 1)));
    }

    [Theory]
    [InlineData(StartupMode.Open)]
    [InlineData(StartupMode.SignIn)]
    public void OtherDwordValuesKeepTheSavedMode(StartupMode saved)
    {
        Assert.Equal(saved, DropdownRules.InitialChoice(saved, new LogonRead(LogonReadKind.Dword, 2)));
    }

    [Theory]
    [InlineData(StartupMode.Open)]
    [InlineData(StartupMode.SignIn)]
    public void UnreadableTrayValueKeepsTheSavedMode(StartupMode saved)
    {
        Assert.Equal(saved, DropdownRules.InitialChoice(saved, new LogonRead(LogonReadKind.Unreadable)));
    }

    [Fact]
    public void AbsentAndOneDifferForSavedOpen()
    {
        Assert.Equal(StartupMode.SignIn, DropdownRules.InitialChoice(StartupMode.Open, new LogonRead(LogonReadKind.Absent)));
        Assert.Equal(StartupMode.Open, DropdownRules.InitialChoice(StartupMode.Open, new LogonRead(LogonReadKind.Dword, 1)));
    }

    [Fact]
    public void MinimizeHidesForTray()
    {
        Assert.True(DropdownRules.IsHiddenOnMinimize(StartupMode.Tray));
    }

    [Fact]
    public void MinimizeHidesForSignIn()
    {
        Assert.True(DropdownRules.IsHiddenOnMinimize(StartupMode.SignIn));
    }

    [Fact]
    public void MinimizeDoesNotHideForOpen()
    {
        Assert.False(DropdownRules.IsHiddenOnMinimize(StartupMode.Open));
    }

    [Fact]
    public void MinimizeDoesNotHideForMinimized()
    {
        Assert.False(DropdownRules.IsHiddenOnMinimize(StartupMode.Minimized));
    }

    [Fact]
    public void ShownAtStartForOpen()
    {
        Assert.True(DropdownRules.IsShownAtStart(StartupMode.Open));
    }

    [Fact]
    public void ShownAtStartForMinimized()
    {
        Assert.True(DropdownRules.IsShownAtStart(StartupMode.Minimized));
    }

    [Fact]
    public void NotShownAtStartForTray()
    {
        Assert.False(DropdownRules.IsShownAtStart(StartupMode.Tray));
    }

    [Fact]
    public void NotShownAtStartForSignIn()
    {
        Assert.False(DropdownRules.IsShownAtStart(StartupMode.SignIn));
    }

    [Fact]
    public void EveryStartupModeHasShowAndHideExpectation()
    {
        foreach (var mode in Enum.GetValues<StartupMode>())
        {
            bool shown = mode is StartupMode.Open or StartupMode.Minimized;
            bool hidden = mode is StartupMode.Tray or StartupMode.SignIn;
            Assert.Equal(shown, DropdownRules.IsShownAtStart(mode));
            Assert.Equal(hidden, DropdownRules.IsHiddenOnMinimize(mode));
        }
    }
}
