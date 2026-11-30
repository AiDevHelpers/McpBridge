using Microsoft.Win32;

namespace AiDevHelpers.Tray;

/// <summary>One string value in the per-user Run key (unit 8.2). Tests use a fake.</summary>
public interface IRunKey
{
    string? Get();

    void Set(string value);

    void Delete();
}

/// <summary>The real key: HKCU\Software\Microsoft\Windows\CurrentVersion\Run, value name "AiDevHelpers".</summary>
public sealed class RegistryRunKey : IRunKey
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AiDevHelpers";

    public string? Get() => Registry.CurrentUser.OpenSubKey(KeyPath)?.GetValue(ValueName) as string;

    public void Set(string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        key.SetValue(ValueName, value, RegistryValueKind.String);
    }

    public void Delete()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

/// <summary>
/// Starts the tray at sign-in (unit 8.2). The value is the installed tray exe, quoted. A stale or different value counts as off, and
/// enabling overwrites it.
/// </summary>
public sealed class RunAtLogin(IRunKey key, string trayExePath)
{
    private readonly string _value = "\"" + trayExePath + "\"";

    public bool IsEnabled => key.Get() == _value;

    public void Enable() => key.Set(_value);

    public void Disable()
    {
        if (key.Get() is not null)
        {
            key.Delete();
        }
    }
}
