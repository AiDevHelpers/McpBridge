namespace AiDevHelpers.Common;

/// <summary>
/// Appends one line per timed step (a tool call, an approval wait, a git process) to call-timing.log, so a slow call can be
/// split into the step that took the time. Writes never throw: a timing line is lost rather than failing the call.
/// </summary>
public static class CallTimingLog
{
    private static readonly object Gate = new();

    /// <summary>The log every timing line is written to.</summary>
    public static string DefaultLogPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "logs", "call-timing.log");

    /// <summary>Where lines are written. Tests point it at a scratch file.</summary>
    public static string LogPath { get; set; } = DefaultLogPath;

    /// <summary>Records one step: its name, how long it took, and a short detail (outcome, target or exit code).</summary>
    public static void Record(string step, TimeSpan elapsed, string detail = "")
    {
        var line = $"{DateTime.UtcNow:O} {step} elapsedMs={elapsed.TotalMilliseconds:F0}" + (detail.Length == 0 ? string.Empty : $" {detail}");
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath, line + Environment.NewLine);
            }
        }
        catch (IOException)
        {
            // A timing line is lost rather than failing the call.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: the log folder may not be writable for this account.
        }
    }
}
