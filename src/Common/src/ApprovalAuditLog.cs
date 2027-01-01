namespace AiDevHelpers.Common;

/// <summary>
/// Appends one line per approval decision to approvals.log: the tool, its danger level, what the call acted on, the reason the caller
/// gave, and the outcome (approved, denied, timed out, no reply, or refused before the person was asked). The call's arguments are not
/// written, since they can hold secrets. Writes never throw: a line is lost rather than failing the call.
/// </summary>
public static class ApprovalAuditLog
{
    private static readonly object Gate = new();

    /// <summary>The log every decision line is written to.</summary>
    public static string DefaultLogPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "logs", "approvals.log");

    /// <summary>Where lines are written. Tests point it at a scratch file.</summary>
    public static string LogPath { get; set; } = DefaultLogPath;

    /// <summary>Records one decision. The reason is cut to 200 characters and its line breaks are replaced, so each decision is one line.</summary>
    public static void Record(string tool, string level, string action, string target, string plugin, string reason, string outcome, TimeSpan elapsed)
    {
        var line = $"{DateTime.UtcNow:O} outcome={outcome} tool={tool} level={level} action={Clean(action)} target={Clean(target)} "
            + $"plugin={Clean(plugin)} elapsedMs={elapsed.TotalMilliseconds:F0} reason=\"{Clean(reason, 200)}\"";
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
            // A decision line is lost rather than failing the call.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: the log folder may not be writable for this account.
        }
    }

    private static string Clean(string value, int max = 120)
    {
        var flat = value.ReplaceLineEndings(" ").Replace('"', '\'');
        return flat.Length <= max ? flat : flat[..max] + "...";
    }
}
