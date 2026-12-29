using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>The host's own key in a plugin's section, <c>plugins.&lt;id&gt;.logLevel</c>. Global only.</summary>
public static class PluginLogLevel
{
    public const string Key = "logLevel";
    public const string Default = "Information";

    /// <summary>The level names, lowest first; these are the names of the logging levels.</summary>
    public static IReadOnlyList<string> Names { get; } = ["Trace", "Debug", "Information", "Warning", "Error", "Critical", "None"];

    public static SettingDescriptor Descriptor { get; } = new(Key, SettingKind.Dropdown, "SettingLabelPluginLogLevel", "SettingDescriptionPluginLogLevel")
    {
        Default = Default,
        Choices = [.. Names.Select(n => new SettingChoice(n, n))],
    };
}
