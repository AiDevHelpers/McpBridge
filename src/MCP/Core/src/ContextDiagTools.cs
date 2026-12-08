using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.MCP.Core.ContextDiag;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core;

/// <summary>
/// Context tools ported from TokenSaver: per-agent context preferences now, with the cache hygiene, context builder and
/// diagnostics tools to follow.
/// </summary>
[ToolCategory("diagnostics")]
[McpServerToolType]
internal sealed class ContextDiagTools
{
    [McpServerTool]
    [SafeTool]
    [Description("Save a per-agent context preference to .aidevhelpers/preferences.json under the workspace root. Use it for agents that will not ask for missing content (for example Copilot or Continue). Only the fields given are changed; the rest keep their stored values.")]
    public async Task<string> SetAgentPreference(
        [Description("Agent family name, for example Copilot, Continue or Cursor")] string agentFamily,
        [Description("true sends full file content instead of summaries")] bool? preferFullFileContent = null,
        [Description("Per-file token limit override. 0 uses the adapter default")] int? maxFileSizeTokens = null,
        [Description("true splits files over the limit at logical boundaries instead of truncating them")] bool? splitLargeFiles = null,
        [Description("Full path of the workspace root folder")] string? workspaceRoot = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(agentFamily))
        {
            return Json(new { ok = false, error = Strings.Get("ContextAgentFamilyRequired") });
        }

        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
        {
            return Json(new { ok = false, error = Strings.Get("ContextWorkspaceRequired") });
        }

        try
        {
            WorkspacePreferences prefs = await WorkspacePreferenceStore.LoadAsync(workspaceRoot, ct);
            if (!prefs.Agents.TryGetValue(agentFamily, out AgentPreferences? agent))
            {
                agent = new AgentPreferences();
            }

            if (preferFullFileContent is { } full)
            {
                agent.PreferFullFileContent = full;
            }

            if (maxFileSizeTokens is { } max)
            {
                agent.MaxFileSizeTokens = max;
            }

            if (splitLargeFiles is { } split)
            {
                agent.SplitLargeFiles = split;
            }

            prefs.Agents[agentFamily] = agent;
            await WorkspacePreferenceStore.SaveAsync(workspaceRoot, prefs, ct);
            return Json(new { ok = true, agentFamily, preferences = agent, path = WorkspacePreferenceStore.PathFor(workspaceRoot) });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
