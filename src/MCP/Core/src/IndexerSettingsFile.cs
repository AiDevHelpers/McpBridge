using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>The indexer settings the tray edits: root folders, index folder and base ref. Null or empty means "not set here".</summary>
public sealed record IndexerSettings(IReadOnlyList<string> Roots, string? IndexDirectory, string? BaseRef);

/// <summary>
/// The tray-owned file that holds the indexer settings (<c>%LocalAppData%\AiDevHelpers\indexer.json</c>, a "CodeIndex" section). Both MCP
/// servers load it as the last configuration source, so what is set here wins over appsettings. A change applies when the server starts.
/// The file holds no secret. A damaged file reads as empty settings and is rewritten whole by the next save.
/// </summary>
public static class IndexerSettingsFile
{
    private const string Section = "CodeIndex";

    public static string DefaultPath() =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiDevHelpers", "indexer.json");

    public static IndexerSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not JsonObject root || root[Section] is not JsonObject section)
            {
                return new IndexerSettings([], null, null);
            }

            var roots = section["Roots"] is JsonArray array
                ? array.Select(n => n?.GetValue<string>()).Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).ToList()
                : [];
            return new IndexerSettings(roots, Text(section, "IndexDirectory"), Text(section, "BaseRef"));
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or FormatException or UnauthorizedAccessException)
        {
            return new IndexerSettings([], null, null);
        }
    }

    /// <summary>Writes the settings atomically (temp file, then replace). Empty values are left out so they fall back to the layer below.</summary>
    public static void Save(string path, IndexerSettings settings)
    {
        var section = new JsonObject();
        if (settings.Roots.Count > 0)
        {
            section["Roots"] = new JsonArray(settings.Roots.Select(r => (JsonNode?)JsonValue.Create(r)).ToArray());
        }

        if (!string.IsNullOrWhiteSpace(settings.IndexDirectory))
        {
            section["IndexDirectory"] = settings.IndexDirectory;
        }

        if (!string.IsNullOrWhiteSpace(settings.BaseRef))
        {
            section["BaseRef"] = settings.BaseRef;
        }

        var folder = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var temp = path + ".tmp";
        File.WriteAllText(temp, new JsonObject { [Section] = section }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Adds a root folder (full path). False when it is already listed (case-insensitive) or is not a rooted path.</summary>
    public static bool AddRoot(string path, string root)
    {
        if (!System.IO.Path.IsPathRooted(root))
        {
            return false;
        }

        var current = Load(path);
        var full = System.IO.Path.GetFullPath(root);
        if (current.Roots.Contains(full, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        Save(path, current with { Roots = [.. current.Roots, full] });
        return true;
    }

    /// <summary>Removes a root folder. False when it was not listed.</summary>
    public static bool RemoveRoot(string path, string root)
    {
        var current = Load(path);
        var kept = current.Roots.Where(r => !string.Equals(r, root, StringComparison.OrdinalIgnoreCase)).ToList();
        if (kept.Count == current.Roots.Count)
        {
            return false;
        }

        Save(path, current with { Roots = kept });
        return true;
    }

    private static string? Text(JsonObject section, string name) =>
        section[name] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;
}
