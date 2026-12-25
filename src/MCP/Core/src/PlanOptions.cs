using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Server settings for the plan tools, read from the global settings file (<c>plan.*</c> keys).
/// <c>OrchestratorModelType</c> is the model type (from <c>modelServer.modelTypes</c>) that runs each plan unit as its task orchestrator; it must be a chat type.
/// </summary>
public sealed class PlanOptions
{
    public string OrchestratorModelType { get; set; } = "plan-orchestrator";

    /// <summary>Reads the global <c>plan.*</c> keys over the defaults. A missing key keeps its default.</summary>
    public void Apply(SettingsResolver settings)
    {
        OrchestratorModelType = settings.GlobalText(SettingKeys.PlanOrchestratorModelType, OrchestratorModelType);
    }
}
