using System.IO;
using System.Text.Json;

namespace AiDevHelpers.Tray;

/// <summary>
/// The extension version an IDE reports in its instance manifest (%ProgramData%\AiDevHelpers\vs-instances\&lt;pid&gt;.json).
/// Reads the newest manifest of that IDE that carries a version; null when none does.
/// </summary>
public static class InstanceVersions
{
    /// <summary>The manifest folder the bridges write to.</summary>
    public static string DefaultFolder =>
        Path.Combine(System.Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData", "AiDevHelpers", "vs-instances");

    /// <summary>
    /// logRootMatch narrows the manifests to one channel: a VS Code log root names its install ("Code" or "Code - Insiders").
    /// Null takes every manifest of the IDE.
    /// </summary>
    public static string? ForIde(string folder, string ide, Func<string, bool>? logRootMatch = null)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        string? best = null;
        var bestUpdated = DateTime.MinValue;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;
                if (!root.TryGetProperty("ide", out var element) || element.GetString() != ide)
                {
                    continue;
                }

                if (logRootMatch is not null && !LogRootsMatch(root, logRootMatch))
                {
                    continue;
                }

                if (!root.TryGetProperty("extensionVersion", out var version) || string.IsNullOrEmpty(version.GetString()))
                {
                    continue;
                }

                var updated = root.TryGetProperty("updatedUtc", out var when) && when.TryGetDateTime(out var parsed) ? parsed : DateTime.MinValue;
                if (best is null || updated > bestUpdated)
                {
                    best = version.GetString();
                    bestUpdated = updated;
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
            {
                // A manifest being written or not JSON is skipped; the next listing reads it again.
            }
        }

        return best;
    }

    private static bool LogRootsMatch(JsonElement root, Func<string, bool> match)
    {
        if (!root.TryGetProperty("logRoots", out var roots) || roots.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var item in roots.EnumerateArray())
        {
            if (item.GetString() is { } text && match(text))
            {
                return true;
            }
        }

        return false;
    }
}
