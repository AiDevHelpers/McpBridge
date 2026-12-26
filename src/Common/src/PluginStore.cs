using System.Text.Json;

namespace AiDevHelpers.Common;

/// <summary>What the person trusts: user plugins by manifest hash, and the folders plugins are being developed in.</summary>
public sealed record PluginStoreData(IReadOnlyDictionary<string, string> Trusted, IReadOnlyList<string> DevFolders)
{
    /// <summary>Plugin id to the publisher key it is bound to, base64. A bound plugin must be signed by that key.</summary>
    public IReadOnlyDictionary<string, string> PublisherKeys { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Contract id to the only plugin that may provide it.</summary>
    public IReadOnlyDictionary<string, string> ContractBindings { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    public static PluginStoreData Empty { get; } = new(new Dictionary<string, string>(StringComparer.Ordinal), []);
}

/// <summary>
/// The machine-wide plugin store under ProgramData. Only administrators write it (the plugins CLI); the server ignores it unless that
/// is what the file's access list says.
/// </summary>
public static class PluginStore
{
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "plugins");

    public static string FileIn(string folder) => Path.Combine(folder, "store.json");

    public static string UserPluginsIn(string folder) => Path.Combine(folder, "user");

    /// <summary>The stored data. A missing or unreadable file is empty, so nothing is trusted.</summary>
    public static PluginStoreData Load(string folder)
    {
        try
        {
            var path = FileIn(folder);
            if (!File.Exists(path))
            {
                return PluginStoreData.Empty;
            }

            var data = JsonSerializer.Deserialize<PluginStoreData>(File.ReadAllText(path));
            return new PluginStoreData(
                data?.Trusted ?? PluginStoreData.Empty.Trusted,
                data?.DevFolders ?? [])
            {
                PublisherKeys = data?.PublisherKeys ?? PluginStoreData.Empty.PublisherKeys,
                ContractBindings = data?.ContractBindings ?? PluginStoreData.Empty.ContractBindings,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return PluginStoreData.Empty;
        }
    }

    public static void Save(string folder, PluginStoreData data)
    {
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, "store." + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(temp, JsonSerializer.Serialize(data));
        File.Move(temp, FileIn(folder), overwrite: true);
    }
}
