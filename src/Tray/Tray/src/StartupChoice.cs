using System.IO;
using System.Security;

namespace AiDevHelpers.Tray;

/// <summary>The outcome of saving the start dropdown's choice: Ok, or the reason it was not fully saved.</summary>
public sealed record StartupChoiceResult(bool Ok, string Message);

/// <summary>
/// Saves the start dropdown's choice. The settings file is written first, then the signed-in user's TrayAtLogon value: only
/// <see cref="StartupMode.SignIn"/> turns it on. A failure is returned, not thrown, so the caller can tell the user.
/// </summary>
public static class StartupChoice
{
    public static StartupChoiceResult Apply(StartupMode mode, string settingsPath, LogonToggles toggles)
    {
        try
        {
            TraySettings.Write(settingsPath, mode);
            return toggles.SetTray(mode == StartupMode.SignIn)
                ? new StartupChoiceResult(true, string.Empty)
                : new StartupChoiceResult(false, Strings.Get("StartupNoSid"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return new StartupChoiceResult(false, ex.Message);
        }
    }
}
