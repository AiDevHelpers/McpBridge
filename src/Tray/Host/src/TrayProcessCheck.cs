using System.Diagnostics;

namespace AiDevHelpers.Host;

/// <summary>Finds the tray in a session: a process named as the tray, in that session, from this install's exe.</summary>
public sealed class ProcessTrayProbe(string trayExe) : ITrayProbe
{
    private const string ProcessName = "AiDevHelpers.Tray";

    public bool IsRunning(uint session)
    {
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                if ((uint)process.SessionId == session && SameExe(process))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The exe path can be unreadable for a process in another session; an unreadable path is not a match.
    private bool SameExe(Process process)
    {
        try
        {
            var path = process.MainModule?.FileName;
            return path is not null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(trayExe), StringComparison.OrdinalIgnoreCase);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
