using System.Text.Json;
using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>One owner of settings in the schema file: the built-in ones (id <c>core</c>) or a plugin (immutable).</summary>
public sealed record SettingsOwner(
    string Id,
    string Name,
    string State,
    IReadOnlyList<SettingDescriptor> Settings,
    IReadOnlyList<PageDescriptor> Pages,
    IReadOnlyList<PolicyItemDescriptor> PolicyItems);

/// <summary>
/// What settings exist, written by the server for the tray and IDEs, which load no plugin. It holds declarations only, never a
/// stored value. A reader treats it as untrusted: it describes screens, and nothing is allowed because of it.
/// </summary>
public sealed record SettingsSchema(int Version, IReadOnlyList<SettingsOwner> Owners)
{
    public const string CoreId = "core";
    public const string FileName = "settings-schema.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", FileName);

    public static SettingsSchema Create(IEnumerable<SettingsOwner> plugins) => new(
        SettingsModel.Version,
        [new(CoreId, CoreId, "loaded", CoreSettings.Descriptors, [], []), .. plugins]);

    /// <summary>Writes a whole new file and swaps it in, so a reader never sees half of one.</summary>
    public void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, Json));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Null when the file is missing, unreadable, malformed or of a newer version.</summary>
    public static SettingsSchema? TryRead(string path)
    {
        try
        {
            var schema = JsonSerializer.Deserialize<SettingsSchema>(File.ReadAllText(path), Json);
            return schema is { Owners: not null } && schema.Version <= SettingsModel.Version ? schema : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
