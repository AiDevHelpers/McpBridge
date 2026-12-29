using System.IO;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Plugins;
using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.Tray;

/// <summary>One policy row a plugin adds, with what it starts at and what applies now.</summary>
public sealed record PluginPolicyRow(string Key, PolicyItemDescriptor Item, ToolMode Current);

/// <summary>
/// The Plugins tab's logic, free of WPF. What plugins have comes from the schema file the server wrote; it is only used to draw,
/// and every change is checked again where it is written. Repo values are written here; global values need the elevated command.
/// </summary>
public sealed class PluginsTabModel(
    string schemaPath,
    PluginSettingsStore store,
    Func<string, bool> isProtected,
    Func<IReadOnlyDictionary<string, ToolMode>> modes,
    string? repository,
    Func<IReadOnlyList<string>, Task<(bool Ok, string Message)>> elevated)
{
    public string? Repository => repository;

    public IReadOnlyList<SettingsOwner> Plugins() =>
        SettingsSchema.TryRead(schemaPath)?.Owners.Where(o => o.Id != SettingsSchema.CoreId).ToList() ?? [];

    public IReadOnlyList<ResolvedSetting> Rows(SettingsOwner owner) => Layers(owner).Rows();

    /// <summary>A button runs only for a loaded plugin the policy does not deny; the server checks the same again.</summary>
    public bool CanRun(SettingsOwner owner) =>
        owner.State == "loaded" && modes().TryGetValue(owner.Id, out var mode) && mode != ToolMode.Deny;

    public IReadOnlyList<PluginPolicyRow> PolicyRows(SettingsOwner owner)
    {
        var current = modes();
        return [.. owner.PolicyItems.Select(item =>
        {
            var key = $"{owner.Id}/{item.Id}";
            return new PluginPolicyRow(key, item, current.GetValueOrDefault(key, item.DefaultMode));
        })];
    }

    public Task<(bool Ok, string Message)> SaveAsync(SettingsOwner owner, string key, string value) =>
        repository is null
            ? elevated(["plugins", "config", "set", owner.Id, key, value])
            : Task.FromResult(Try(() => Layers(owner).Set(key, value)));

    public Task<(bool Ok, string Message)> ResetAsync(SettingsOwner owner, string key) =>
        repository is null
            ? elevated(["plugins", "config", "reset", owner.Id, key])
            : Task.FromResult(Try(() => Layers(owner).Reset(key)));

    private static (bool, string) Try(Action write)
    {
        try
        {
            write();
            return (true, string.Empty);
        }
        catch (Exception ex) when (ex is PluginSettingException or IOException or UnauthorizedAccessException)
        {
            return (false, ex.Message);
        }
    }

    private LayeredSettings Layers(SettingsOwner owner) =>
        LayeredSettings.ForPlugin(store, owner.Id, owner.Settings, repository, Environment.UserName + " tray", isProtected);
}
