using AiDevHelpers.Common.Logon;

namespace AiDevHelpers.Tray;

/// <summary>
/// The two logon settings. TrayAtLogon is the signed-in user's own value (HKU): the start dropdown sets it, and the Services warning only reads it. BrokerAtLogon is machine-wide
/// (HKLM) and only an administrator can set it, through the elevated writer (one UAC prompt).
/// </summary>
public sealed class LogonToggles(ILogonRegistry registry, string? sid, BrokerAtLogonWriter writer, Func<bool> isAdministrator)
{
    public bool IsAdministrator => isAdministrator();

    public LogonFlag Tray() => LogonSettings.TrayAtLogon(registry, sid);

    /// <summary>The raw tray value, so the caller can tell absent from 1.</summary>
    public LogonRead TrayRead() => LogonSettings.TrayAtLogonRead(registry, sid);

    /// <summary>Writes the user's TrayAtLogon value. Returns false when the signed-in user has no SID to write under.</summary>
    public bool SetTray(bool on)
    {
        if (string.IsNullOrEmpty(sid))
        {
            return false;
        }

        LogonSettings.WriteTrayAtLogon(registry, sid, on);
        return true;
    }

    public LogonFlag Broker() => LogonSettings.BrokerAtLogon(registry);

    public Task<ElevatedResult> SetBrokerAsync(bool on, CancellationToken ct) => writer.SetAsync(on, ct);
}
