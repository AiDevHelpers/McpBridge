using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AiDevHelpers.Common.Logon;

/// <summary>Result of reading a logon setting: On, Off, or Unreadable (try again later).</summary>
public enum LogonFlag
{
    On,
    Off,
    Unreadable,
}

public enum LogonReadKind
{
    Absent,
    Dword,
    WrongType,
    Unreadable,
}

public readonly record struct LogonRead(LogonReadKind Kind, int Value = 0);

/// <summary>Registry seam so the logon settings can be tested with a fake root.</summary>
public interface ILogonRegistry
{
    LogonRead Read(string root, string subKey, string valueName);

    void Write(string root, string subKey, string valueName, int value);
}

/// <summary>Reads and writes the two logon settings. Junk or wrong-type values count as the default.</summary>
public static class LogonSettings
{
    public const string TrayValueName = "TrayAtLogon";
    public const string BrokerValueName = "BrokerAtLogon";
    public const string AppKey = @"SOFTWARE\AiDevHelpers";
    public const string TrayAppKey = @"Software\AiDevHelpers";

    /// <summary>HKU\&lt;sid&gt;\Software\AiDevHelpers, absent = on.</summary>
    public static LogonFlag TrayAtLogon(ILogonRegistry registry, string? sid)
    {
        if (sid is null)
        {
            return LogonFlag.Unreadable;
        }

        var read = registry.Read("HKU", $"{sid}\\{TrayAppKey}", TrayValueName);
        return read.Kind switch
        {
            LogonReadKind.Unreadable => LogonFlag.Unreadable,
            LogonReadKind.Dword => read.Value == 0 ? LogonFlag.Off : LogonFlag.On,
            _ => LogonFlag.On,
        };
    }

    /// <summary>The raw tray value, so a caller can tell absent from 1. A null SID is Unreadable and the registry is not read.</summary>
    public static LogonRead TrayAtLogonRead(ILogonRegistry registry, string? sid)
    {
        if (sid is null)
        {
            return new LogonRead(LogonReadKind.Unreadable);
        }

        return registry.Read("HKU", $"{sid}\\{TrayAppKey}", TrayValueName);
    }

    /// <summary>HKLM\SOFTWARE\AiDevHelpers, absent = off. Only the value 1 turns it on.</summary>
    public static LogonFlag BrokerAtLogon(ILogonRegistry registry)
    {
        var read = registry.Read("HKLM", AppKey, BrokerValueName);
        return read.Kind == LogonReadKind.Dword && read.Value == 1 ? LogonFlag.On : LogonFlag.Off;
    }

    public static void WriteTrayAtLogon(ILogonRegistry registry, string sid, bool on)
    {
        ArgumentException.ThrowIfNullOrEmpty(sid);
        registry.Write("HKU", $"{sid}\\{TrayAppKey}", TrayValueName, on ? 1 : 0);
    }
}

/// <summary>Production registry seam over the real hives.</summary>
[SupportedOSPlatform("windows")]
public sealed class RegistryLogonRegistry : ILogonRegistry
{
    public LogonRead Read(string root, string subKey, string valueName)
    {
        try
        {
            using var key = OpenRoot(root).OpenSubKey(subKey, writable: false);
            if (key is null)
            {
                return new LogonRead(LogonReadKind.Absent);
            }

            var raw = key.GetValue(valueName);
            return raw switch
            {
                null => new LogonRead(LogonReadKind.Absent),
                int dword => new LogonRead(LogonReadKind.Dword, dword),
                _ => new LogonRead(LogonReadKind.WrongType),
            };
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new LogonRead(LogonReadKind.Unreadable);
        }
    }

    public void Write(string root, string subKey, string valueName, int value)
    {
        using var key = OpenRoot(root).CreateSubKey(subKey, writable: true);
        key.SetValue(valueName, value, RegistryValueKind.DWord);
    }

    private static RegistryKey OpenRoot(string root) => root switch
    {
        "HKU" => Registry.Users,
        "HKLM" => Registry.LocalMachine,
        _ => throw new ArgumentOutOfRangeException(nameof(root), root, "Unknown registry root."),
    };
}
