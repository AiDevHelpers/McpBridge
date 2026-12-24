using System.Text.Json.Nodes;

namespace AiDevHelpers.Common;

/// <summary>
/// Reads and writes one key of a small JSON object file, keeping every other key. Used by the per-repo and machine-wide
/// settings files, which both follow this shape.
/// </summary>
public static class JsonObjectFile
{
    private static readonly System.Text.Json.JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The file's root object, or null when the file is missing, unreadable, or not a JSON object.</summary>
    public static JsonObject? TryReadObject(string path)
    {
        try
        {
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>The string value under <paramref name="key"/>, or null when the file or key is missing or not a string.</summary>
    public static string? ReadString(string path, string key)
    {
        var root = TryReadObject(path);
        return root?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    /// <summary>
    /// Writes the object indented with a trailing newline, through a temp file that is then moved over <paramref name="path"/>.
    /// Windows can refuse the move for a moment while a scanner or indexer holds the file, so the move is retried briefly.
    /// </summary>
    public static void WriteAtomic(string path, JsonObject root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(Indented) + "\n");
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (UnauthorizedAccessException) when (attempt < 10)
            {
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>Sets <paramref name="key"/> in the file, keeping other keys; a null value removes the key. Creates the folder.</summary>
    public static void WriteString(string path, string key, string? value)
    {
        JsonObject root = File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject existing ? existing : new JsonObject();
        if (value is null)
        {
            root.Remove(key);
        }
        else
        {
            root[key] = value;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString());
    }
}
