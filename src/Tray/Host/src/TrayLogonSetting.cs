using AiDevHelpers.Common.Logon;
using AiDevHelpers.Helpers.WindowsSession;

namespace AiDevHelpers.Host;

/// <summary>
/// Reads TrayAtLogon for the user in a session. Unreadable when the user's SID cannot be resolved, the hive is not loaded, or the read throws:
/// the watchdog then starts nothing that tick (a tray it has already seen running is still relaunched).
/// </summary>
public static class TrayLogonSetting
{
    public static LogonFlag For(uint session, ILogonRegistry registry, Func<uint, string?> sidOf)
    {
        try
        {
            return LogonSettings.TrayAtLogon(registry, sidOf(session));
        }
        catch (Exception)
        {
            return LogonFlag.Unreadable;
        }
    }

    /// <summary>The reader the service uses: the session's user SID, then the HKU hive.</summary>
    public static Func<uint, LogonFlag> Reader(ILogonRegistry registry) =>
        session => For(session, registry, s => UserSession.GetUserSid(s)?.Value);
}
