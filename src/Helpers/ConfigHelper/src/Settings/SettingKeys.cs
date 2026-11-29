namespace AiDevHelpers.Helpers.ConfigHelper.Settings;

/// <summary>Toggle keys and their defaults. Intercepts are on unless a repo or the global file turns them off.</summary>
public static class SettingKeys
{
    public const string ContextClean = "intercepts.contextClean";
    public const string DraftGuidance = "intercepts.draftGuidance";
    public const string DebuggerTelemetry = "intercepts.debuggerTelemetry";
    public const string InstructionStore = "skills.instructionStore";

    public static IReadOnlyDictionary<string, bool> Defaults { get; } = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        [ContextClean] = true,
        [DraftGuidance] = false,
        [DebuggerTelemetry] = true,
        [InstructionStore] = true,
    };
}

