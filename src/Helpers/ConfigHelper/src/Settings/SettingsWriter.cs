using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>
/// Writes one toggle in a settings file. Only the tray calls this; MCP clients never write settings.
/// Writes go to a temp file first and then replace the target, so a crash never leaves a half-written file.
/// </summary>
public static class SettingsWriter
{
    /// <summary>Sets a key to true or false. Rewrites the file, keeping the other valid keys.</summary>
    public static void Set(string path, string key, bool value)
    {
        RequireKnown(key);
        var root = Existing(path);
        root[key] = value;
        Save(path, root);
    }

    /// <summary>Sets a text key (ollama.strategy, models.backend). Every other key in the file is kept.</summary>
    public static void SetText(string path, string key, string value)
    {
        if (!SettingKeys.ValueKeys.Contains(key))
        {
            throw new ArgumentException(Strings.Format("SettingUnknown", key), nameof(key));
        }

        var root = Existing(path);
        root[key] = value;
        Save(path, root);
    }

    /// <summary>Removes a key, so the file no longer overrides it and the layer below applies.</summary>
    public static void Clear(string path, string key)
    {
        if (!SettingKeys.Defaults.ContainsKey(key) && !SettingKeys.ValueKeys.Contains(key))
        {
            throw new ArgumentException(Strings.Format("SettingUnknown", key), nameof(key));
        }

        var root = Existing(path);
        root.Remove(key);
        Save(path, root);
    }

    private static void RequireKnown(string key)
    {
        if (!SettingKeys.Defaults.ContainsKey(key))
        {
            throw new ArgumentException(Strings.Format("SettingUnknown", key), nameof(key));
        }
    }

    // Keeps every property already in the file, so writing one key never drops another.
    // A file that is missing or not a JSON object starts empty.
    private static JsonObject Existing(string path)
    {
        if (!File.Exists(path))
        {
            return new JsonObject();
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new JsonObject();
        }
    }

    private static void Save(string path, JsonObject root)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);

        var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";

        var temp = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, json);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}

