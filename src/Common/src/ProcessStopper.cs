using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace AiDevHelpers.Common;

/// <summary>
/// The one place this code stops a process, a service or the application. Every stop is appended to a single log with
/// the reason and the calling method, so an unexpected stop can be traced to its caller.
/// </summary>
public static class ProcessStopper
{
    private static readonly object Gate = new();

    /// <summary>The log every stop is written to.</summary>
    public static string DefaultLogPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "logs", "process-stops.log");

    /// <summary>Where stops are written. Tests point it at a scratch file.</summary>
    public static string LogPath { get; set; } = DefaultLogPath;

    /// <summary>Kills the process and its whole tree. A process that already exited is logged and left alone.</summary>
    public static void Kill(Process process, string reason, [CallerMemberName] string caller = "")
    {
        Record($"kill process {process.Id} {process.ProcessName}", reason, caller);
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
    }

    /// <summary>Logs a stop that has no process handle to kill: a service stop, an application exit or a window close.</summary>
    public static void Record(string action, string reason, [CallerMemberName] string caller = "")
    {
        var line = $"{DateTime.UtcNow:O} {action} | reason: {reason} | caller: {caller}";
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, line + Environment.NewLine);
        }
    }
}



