using AiDevHelpers.Common.Logon;

namespace AiDevHelpers.Tray;

/// <summary>Pure rules for the "When the tray starts" dropdown and the start mode it implies.</summary>
public static class DropdownRules
{
    /// <summary>
    /// The choice shown on first load. An unset or wrong-typed tray value starts on At sign-in;
    /// 0, 1, another number, or an unreadable value keeps the saved mode.
    /// </summary>
    public static StartupMode InitialChoice(StartupMode saved, LogonRead tray) =>
        tray.Kind is LogonReadKind.Absent or LogonReadKind.WrongType ? StartupMode.SignIn : saved;

    /// <summary>Minimizing hides the window in the tray for Tray and SignIn.</summary>
    public static bool IsHiddenOnMinimize(StartupMode mode) => mode is StartupMode.Tray or StartupMode.SignIn;

    /// <summary>The window is shown at start for Open and Minimized; Tray and SignIn start hidden.</summary>
    public static bool IsShownAtStart(StartupMode mode) => mode is StartupMode.Open or StartupMode.Minimized;
}
