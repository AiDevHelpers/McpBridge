using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>
/// Writes one toggle in a settings file. The tray and the elevated command line call this; MCP clients never write settings.
/// Writes go to a temp file first and then replace the target, so a crash never leaves a half-written file.
/// </summary>
public static class SettingsWriter
{
    /// <summary>Sets a key to true or false. Rewrites the file, keeping the other valid keys.</summary>
    public static void Set(string path, string key, bool value)
    {
        RequireKnown(key);
        Change(path, root => root[key] = value);
    }

    /// <summary>Sets a text key (ollama.strategy, models.backend). Every other key in the file is kept.</summary>
    public static void SetText(string path, string key, string value)
    {
        if (!SettingKeys.ValueKeys.Contains(key))
        {
            throw new ArgumentException(Strings.Format("SettingUnknown", key), nameof(key));
        }

        Change(path, root => root[key] = value);
    }

    /// <summary>Removes a key, so the file no longer overrides it and the layer below applies.</summary>
    public static void Clear(string path, string key)
    {
        if (!SettingKeys.Defaults.ContainsKey(key) && !SettingKeys.ValueKeys.Contains(key))
        {
            throw new ArgumentException(Strings.Format("SettingUnknown", key), nameof(key));
        }

        Change(path, root => root.Remove(key));
    }

    private static void RequireKnown(string key)
    {
        if (!SettingKeys.Defaults.ContainsKey(key))
        {
            throw new ArgumentException(Strings.Format("SettingUnknown", key), nameof(key));
        }
    }

    // Keeps every property already in the file, so writing one key never drops another.
    // A missing file starts empty. One that cannot be read or parsed is the person's to fix, never ours to replace.
    private static JsonObject Existing(string path) => !File.Exists(path)
        ? new JsonObject()
        : AiDevHelpers.Common.JsonObjectFile.TryReadObject(path) ?? throw new IOException(Strings.Format("SettingsNotRewritten", path));

    /// <summary>
    /// Reads the object in a settings file, applies the change and replaces the file, under a lock other processes honor. A file that
    /// cannot be read or parsed throws <see cref="IOException"/> and stays as it is.
    /// </summary>
    public static void Change(string path, Action<JsonObject> change)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var held = Lock(path + ".lock");
        var root = Existing(path);
        change(root);
        Save(path, root);
    }

    // A lock file works across users and processes, and goes away with the last handle.
    private static FileStream Lock(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 200)
            {
                Thread.Sleep(25);
            }
        }
    }

    private static void Save(string path, JsonObject root)
    {
        var directory = Path.GetDirectoryName(path)!;

        var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";

        var temp = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, json);
            AiDevHelpers.Common.HeldFile.Replace(temp, path);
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

