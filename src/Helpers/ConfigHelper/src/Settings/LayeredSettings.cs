using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>Whether the edited level holds its own value.</summary>
public enum OverrideState
{
    Inherited,
    Custom,
}

/// <summary>One setting at the edited level (immutable).</summary>
/// <param name="Descriptor">What the setting is.</param>
/// <param name="Value">The value in effect.</param>
/// <param name="Source">The level it comes from.</param>
/// <param name="InheritedValue">What applies when this level holds nothing.</param>
/// <param name="State">Whether this level holds a value.</param>
/// <param name="Ignored">True when this level holds a value that does not count.</param>
public sealed record ResolvedSetting(
    SettingDescriptor Descriptor, string? Value, SettingSource Source, string? InheritedValue, OverrideState State, bool Ignored);

/// <summary>
/// The settings of one owner at one level: global when <c>repository</c> is null, else that repo. Which value counts is
/// <see cref="SettingRules"/>, the same rule a plugin reads through. Keys a repo may not set are not offered for a repo.
/// </summary>
public sealed class LayeredSettings(
    IReadOnlyList<SettingDescriptor> settings,
    string? repository,
    Func<string, string?, string?> find,
    Action<SettingDescriptor, string, string?> set,
    Action<SettingDescriptor, string?> reset)
{
    public string? Repository => repository;

    /// <summary>The settings of a plugin. Global values count only while administrators alone can write the file.</summary>
    public static LayeredSettings ForPlugin(
        PluginSettingsStore store, string pluginId, IReadOnlyList<SettingDescriptor> settings, string? repository, string actor,
        Func<string, bool> globalIsProtected) => new(
            settings,
            repository,
            (key, level) => level is null && !globalIsProtected(store.GlobalPath) ? null : store.Find(pluginId, key, level),
            (setting, value, level) => store.Set(pluginId, setting, value, level, actor),
            (setting, level) => store.Reset(pluginId, setting, level, actor));

    public IReadOnlyList<ResolvedSetting> Rows() => [.. settings.Where(Offered).Select(Resolve)];

    public ResolvedSetting Row(string key) => Resolve(Declared(key));

    public void Set(string key, string value)
    {
        var setting = Declared(key);
        if (!SettingValidator.IsValid(setting, value))
        {
            throw new PluginSettingException(SettingValidator.InvalidValueCode, Strings.Format("PluginSettingInvalid", key));
        }

        set(setting, value, repository);
    }

    /// <summary>Writes the inherited value at this level; false when there is nothing to copy or the level already has one.</summary>
    public bool Customize(string key)
    {
        var row = Row(key);
        if (row.State == OverrideState.Custom || row.InheritedValue is null)
        {
            return false;
        }

        Set(key, row.InheritedValue);
        return true;
    }

    public void Reset(string key) => reset(Declared(key), repository);

    private bool Offered(SettingDescriptor setting) =>
        !setting.IsSecret && (repository is null ? setting.Scope != SettingScopeMode.RepoOnly : SettingRules.AllowsRepo(setting));

    private SettingDescriptor Declared(string key) =>
        settings.FirstOrDefault(s => s.Key == key && Offered(s))
        ?? throw new PluginSettingException(PluginSettingsStore.NotAllowedInRepoCode, Strings.Format("PluginSettingScope", key));

    private ResolvedSetting Resolve(SettingDescriptor setting)
    {
        var global = find(setting.Key, null);
        if (repository is null)
        {
            var effective = SettingRules.Resolve(setting, global, null);
            return new(setting, effective.Value, effective.Source, setting.Default, State(global), effective.GlobalIgnored);
        }

        var local = find(setting.Key, repository);
        var resolved = SettingRules.Resolve(setting, global, local);
        return new(setting, resolved.Value, resolved.Source, SettingRules.Resolve(setting, global, null).Value, State(local), resolved.RepoIgnored);
    }

    private static OverrideState State(string? stored) => stored is null ? OverrideState.Inherited : OverrideState.Custom;
}
