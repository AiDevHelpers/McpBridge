using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.Tray;

/// <summary>The model backends the Models tab offers. Stored as the models.backend text value.</summary>
public static class ModelBackends
{
    public const string SimpleModelServer = "simpleModelServer";
    public const string Ollama = "ollama";

    public static IReadOnlyList<string> All { get; } = [SimpleModelServer, Ollama];
}

/// <summary>The Ollama endpoint selection strategies. Stored as the ollama.strategy text value, lower case.</summary>
public static class ModelStrategies
{
    public const string Failover = "failover";
    public const string RoundRobin = "roundrobin";
    public const string Explicit = "explicit";

    public static IReadOnlyList<string> All { get; } = [Failover, RoundRobin, Explicit];
}

/// <summary>
/// The Models tab's logic, free of WPF so it can be tested. Global only: it reads and writes the global
/// <c>config.json</c>. A repo file cannot change the backend or the strategy.
/// </summary>
public sealed class ModelConfigModel
{
    private readonly string _globalPath;

    public ModelConfigModel(string globalPath) => _globalPath = globalPath;

    /// <summary>The chosen backend. Defaults to SimpleModelServer when the value is missing or unknown.</summary>
    public string Backend =>
        SettingsFile.LoadText(_globalPath, SettingKeys.ModelsBackend) is { } value && ModelBackends.All.Contains(value)
            ? value
            : ModelBackends.SimpleModelServer;

    /// <summary>The endpoint strategy. Defaults to failover when the value is missing or unknown.</summary>
    public string Strategy =>
        SettingsFile.LoadStrategy(_globalPath) is { } value && ModelStrategies.All.Contains(value, StringComparer.OrdinalIgnoreCase)
            ? value.ToLowerInvariant()
            : ModelStrategies.Failover;

    /// <summary>The global endpoint list, as the file has it. Empty when there is none.</summary>
    public IReadOnlyList<OllamaEndpointSetting> Endpoints => SettingsFile.LoadEndpoints(_globalPath).Endpoints ?? [];

    public void SetBackend(string backend)
    {
        if (!ModelBackends.All.Contains(backend))
        {
            throw new ArgumentException("Unknown model backend.", nameof(backend));
        }

        SettingsWriter.SetText(_globalPath, SettingKeys.ModelsBackend, backend);
    }

    public void SetStrategy(string strategy)
    {
        if (!ModelStrategies.All.Contains(strategy))
        {
            throw new ArgumentException("Unknown endpoint strategy.", nameof(strategy));
        }

        SettingsWriter.SetText(_globalPath, SettingKeys.OllamaStrategy, strategy);
    }
}
