using AiDevHelpers.Common.Logon;

namespace AiDevHelpers.Tray;

/// <summary>How the window appears at start.</summary>
public enum StartupShow
{
    Normal,
    Minimized,
    Hidden,
}

/// <summary>The effective start mode and how the window shows, computed once from the saved mode and the tray value.</summary>
public sealed record StartupPlan(StartupMode Mode, StartupShow Show)
{
    public static StartupPlan For(StartupMode saved, LogonRead tray)
    {
        var mode = DropdownRules.InitialChoice(saved, tray);
        var show = mode switch
        {
            StartupMode.Open => StartupShow.Normal,
            StartupMode.Minimized => StartupShow.Minimized,
            _ => StartupShow.Hidden,
        };
        return new StartupPlan(mode, show);
    }
}
