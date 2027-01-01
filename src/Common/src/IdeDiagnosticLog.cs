namespace AiDevHelpers.Common;

/// <summary>
/// Appends one line per IDE decision or bridge result to ide-diagnostics.log: which instances were seen, how a solution was routed,
/// whether a launch was started and why, what the bridge answered, and how each edit ended. Text from the IDE is cut short.
/// Writes never throw: a line is lost rather than failing the call.
/// </summary>
public static class IdeDiagnosticLog
{
    private static readonly object Gate = new();

    /// <summary>The log every line is written to.</summary>
    public static string DefaultLogPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "logs", "ide-diagnostics.log");

    /// <summary>Where lines are written. Tests point it at a scratch file.</summary>
    public static string LogPath { get; set; } = DefaultLogPath;

    /// <summary>Records one line: an area (router, launch, bridge, edit, health) and its message.</summary>
    public static void Record(string area, string message)
    {
        var line = $"{DateTime.UtcNow:O} [{area}] {Clean(message, 600)}";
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
            // A diagnostic line is lost rather than failing the call.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: the log folder may not be writable for this account.
        }
    }

    private static string Clean(string value, int max)
    {
        var flat = value.ReplaceLineEndings(" ");
        return flat.Length <= max ? flat : flat[..max] + "...";
    }
}
