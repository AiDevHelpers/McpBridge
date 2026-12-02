namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>Toggle keys and their defaults. Intercepts are on unless a repo or the global file turns them off.</summary>
public static class SettingKeys
{
    public const string ContextClean = "intercepts.contextClean";
    public const string DraftGuidance = "intercepts.draftGuidance";
    public const string DebuggerTelemetry = "intercepts.debuggerTelemetry";
    public const string InstructionStore = "skills.instructionStore";

    /// <summary>List-valued key (not a toggle): the Ollama endpoints. A repo list replaces the global list.</summary>
    public const string OllamaEndpoints = "ollama.endpoints";

    /// <summary>Text value (not a toggle): how a call picks an Ollama endpoint: failover, round-robin or explicit.</summary>
    public const string OllamaStrategy = "ollama.strategy";

    /// <summary>Text value, global only (not a toggle): the model backend the tray shows, simpleModelServer or ollama.</summary>
    public const string ModelsBackend = "models.backend";

    /// <summary>Every key that is not a bool toggle.</summary>
    public static IReadOnlySet<string> ValueKeys { get; } = new HashSet<string>(StringComparer.Ordinal) { OllamaEndpoints, OllamaStrategy, ModelsBackend };

    public static IReadOnlyDictionary<string, bool> Defaults { get; } = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        [ContextClean] = true,
        [DraftGuidance] = false,
        [DebuggerTelemetry] = true,
        [InstructionStore] = true,
    };
}

