using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>Somewhere a secret value can come from. Null means this source does not have it.</summary>
public interface ISecretSource
{
    string Name { get; }

    string? TryGet(string secretName);
}

/// <summary>A value and where it came from, so a read from plaintext user secrets can be warned about.</summary>
public sealed record ResolvedSecret(string Value, string Source);

/// <summary>
/// Looks in each source in order and stops at the first that has the name. There is no environment-variable source: a secret that is in
/// no source fails and asks, it is never picked up from the process environment.
/// </summary>
public sealed class SecretResolver(IReadOnlyList<ISecretSource> sources)
{
    public ResolvedSecret? Resolve(string secretName)
    {
        foreach (var source in sources)
        {
            var value = source.TryGet(secretName);
            if (value is not null)
                return new ResolvedSecret(value, source.Name);
        }

        return null;
    }
}

public sealed class VaultSecretSource(SecretVault vault, Func<string, string?>? passphrase = null) : ISecretSource
{
    public const string SourceName = "vault";

    public string Name => SourceName;

    /// <summary>Throws <see cref="VaultException"/> when the secret needs a passphrase that was not given or is wrong.</summary>
    public string? TryGet(string secretName) =>
        vault.Contains(secretName) ? vault.Get(secretName, passphrase?.Invoke(secretName)) : null;
}

/// <summary>
/// Reads the .NET user secrets file (<c>%APPDATA%\Microsoft\UserSecrets\&lt;id&gt;\secrets.json</c>) directly; that file is all the user
/// secrets package reads, so no package is needed. The file is plaintext on disk, so a value from here is reported with the source
/// <see cref="SourceName"/> and the caller warns and offers to move it into the vault. Nested keys are joined with ':'.
/// </summary>
public sealed class UserSecretsSource(string secretsFilePath) : ISecretSource
{
    public const string SourceName = "user-secrets";

    public string Name => SourceName;

    public static string PathFor(string userSecretsId)
    {
        if (string.IsNullOrWhiteSpace(userSecretsId) || userSecretsId.IndexOfAny(['\\', '/', ':', '*', '?']) >= 0 || userSecretsId.Contains(".."))
            throw new ArgumentException("Not a valid user secrets id.", nameof(userSecretsId));

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "UserSecrets", userSecretsId, "secrets.json");
    }

    public string? TryGet(string secretName)
    {
        if (!File.Exists(secretsFilePath))
            return null;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(secretsFilePath));
            return Find(document.RootElement, string.Empty, secretName);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Deletes a key once it is in the vault, so the plaintext does not stay on disk or keep winning over the vault. Run it unelevated,
    /// as the user who owns the file. False when the file does not hold the name.
    /// </summary>
    public bool Remove(string secretName)
    {
        if (!File.Exists(secretsFilePath) || (File.GetAttributes(secretsFilePath) & FileAttributes.ReparsePoint) != 0)
            return false;

        if (JsonNode.Parse(File.ReadAllText(secretsFilePath), documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is not JsonObject root
            || !RemoveKey(root, string.Empty, secretName))
        {
            return false;
        }

        var temporary = secretsFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporary, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, secretsFilePath, overwrite: true);
        return true;
    }

    private static bool RemoveKey(JsonObject node, string prefix, string wanted)
    {
        var removed = false;
        foreach (var (name, child) in node.ToList())
        {
            var key = prefix.Length == 0 ? name : prefix + ":" + name;
            if (string.Equals(key, wanted, StringComparison.OrdinalIgnoreCase) && child is not JsonObject)
                removed = node.Remove(name);
            else if (child is JsonObject nested)
                removed |= RemoveKey(nested, key, wanted);
        }

        return removed;
    }

    private static string? Find(JsonElement element, string prefix, string wanted)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        foreach (var property in element.EnumerateObject())
        {
            var key = prefix.Length == 0 ? property.Name : prefix + ":" + property.Name;
            if (property.Value.ValueKind == JsonValueKind.String && string.Equals(key, wanted, StringComparison.OrdinalIgnoreCase))
                return property.Value.GetString();

            var nested = Find(property.Value, key, wanted);
            if (nested is not null)
                return nested;
        }

        return null;
    }
}
