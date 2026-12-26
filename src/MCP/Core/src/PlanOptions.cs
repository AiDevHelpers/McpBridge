using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Server settings for the plan tools, read from the global settings file (<c>plan.*</c> keys).
/// <c>OrchestratorModelType</c> is the model type (from <c>modelServer.modelTypes</c>) that runs each plan unit as its task orchestrator; it must be a chat type.
/// <c>MaxConcurrentUnits</c> is how many plan units may run at the same time (1 to 8, default 4); a value outside that range counts as 4.
/// </summary>
public sealed class PlanOptions
{
    public string OrchestratorModelType { get; set; } = "plan-orchestrator";

    public int MaxConcurrentUnits { get; set; } = PlanConcurrency.Default;

    /// <summary>Reads the global <c>plan.*</c> keys over the defaults. A missing key keeps its default.</summary>
    public void Apply(SettingsResolver settings)
    {
        OrchestratorModelType = settings.GlobalText(SettingKeys.PlanOrchestratorModelType, OrchestratorModelType);
        MaxConcurrentUnits = PlanConcurrency.Parse(settings.GlobalText(SettingKeys.PlanMaxConcurrentUnits, string.Empty));
    }
}
