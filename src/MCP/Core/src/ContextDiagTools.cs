using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.MCP.Core.ContextDiag;
using AiDevHelpers.MCP.Core.ProviderConfig;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core;

/// <summary>
/// Context tools ported from AiDevHelpers: per-agent context preferences now, with the cache hygiene, context builder and
/// diagnostics tools to follow.
/// </summary>
[ToolCategory("diagnostics")]
[McpServerToolType]
internal sealed class ContextDiagTools
{
    [McpServerTool(ReadOnly = false, Destructive = true)]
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

    /// <summary>The key this server's entry gets in each AI client config.</summary>
    internal const string ServerKey = "aidevhelpers";

    /// <summary>Creates the provider service for <see cref="RegisterMcpProviders"/>. Tests replace it to use a temp tree.</summary>
    internal static Func<AiProviderConfigService>? ProviderFactory { get; set; }

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [DangerousTool]
    [Description("Add this MCP server to the config of every installed AI client (VS Code Copilot, Claude Code, Cursor, Continue, Cline, Sixth). Only installed clients are touched; each file is backed up, replaced atomically and read back, and a file that cannot be rewritten faithfully (comments, invalid JSON) is left alone and reported with a reason. Restart the client afterwards. Claude Desktop needs a custom connector instead.")]
    public async Task<string> RegisterMcpProviders(
        [Description("Override the MCP server port. Defaults to the configured port.")] int? port = null, [Description("Required: why this call is needed, in a sentence. The person sees it before approving; a call without it is refused.")] string reason = "",
        CancellationToken ct = default)
    {
        int effectivePort = port ?? McpPortSettings.Read(McpPortSettings.DefaultPath);
        AiProviderConfigService service = ProviderFactory?.Invoke() ?? new AiProviderConfigService(ProviderPaths.Default());
        IReadOnlyList<ConfigUpdateResult> results = await service.UpdateAllProvidersAsync(effectivePort, ServerKey, ct);

        return Json(new
        {
            ok = true,
            endpoint = $"http://localhost:{effectivePort}/mcp",
            serverKey = ServerKey,
            note = results.Count == 0 ? Strings.Get("ProviderNoClients") : null,
            results = results.Select(r => new
            {
                provider = r.Provider.ToString(),
                success = r.Success,
                alreadyConfigured = r.WasAlreadyConfigured,
                path = r.ConfigPath,
                message = r.Message,
                failureReason = r.FailureReason,
            }),
            updated = results.Count(r => r.Success && !r.WasAlreadyConfigured),
            alreadyConfigured = results.Count(r => r.Success && r.WasAlreadyConfigured),
            failed = results.Count(r => !r.Success),
        });
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
