using System.IO;
using System.Text.Json;

namespace AiDevHelpers.Tray;

/// <summary>
/// The result of the last elevated install or uninstall. Those scripts stop the tray, so it cannot read their exit code; each writes
/// last-action.json under ProgramData and the next tray start shows it once. The file is shown as text only and cut to a short length.
/// </summary>
public static class LastActionResult
{
    private const int MaxMessage = 300;

    /// <summary>The status line for a result newer than <paramref name="lastShown"/>, or null when there is none to show.</summary>
    public static string? Pending(string? json, DateTimeOffset? lastShown, out DateTimeOffset at)
    {
        at = default;
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("ok", out var ok) || ok.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || !root.TryGetProperty("at", out var atElement) || !atElement.TryGetDateTimeOffset(out at))
            {
                return null;
            }

            if (lastShown is { } shown && at <= shown)
            {
                return null;
            }

            var action = Clean(root.TryGetProperty("action", out var a) ? a.GetString() : null);
            var message = Clean(root.TryGetProperty("message", out var m) ? m.GetString() : null);
            return Strings.Format(ok.GetBoolean() ? "ActionLastOk" : "ActionLastFailed", Label(action), message);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Reads the result file and the record of what was already shown; returns the line to show now and records it as shown.</summary>
    public static string? Take(string resultPath, string shownPath)
    {
        try
        {
            var json = File.Exists(resultPath) ? File.ReadAllText(resultPath) : null;
            DateTimeOffset? shown = File.Exists(shownPath) && DateTimeOffset.TryParse(File.ReadAllText(shownPath), out var parsed) ? parsed : null;
            var line = Pending(json, shown, out var at);
            if (line is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(shownPath)!);
                File.WriteAllText(shownPath, at.ToString("o"));
            }

            return line;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Label(string action) => action switch
    {
        "install" => ActionLabel.Of(ServiceAction.Install),
        "uninstall" => ActionLabel.Of(ServiceAction.Uninstall),
        _ => action,
    };

    private static string Clean(string? text)
    {
        var kept = new string((text ?? string.Empty).Where(c => !char.IsControl(c)).ToArray());
        return kept.Length > MaxMessage ? kept[..MaxMessage] : kept;
    }
}
