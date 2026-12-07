using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AiDevHelpers.Helpers.ModelServerHelper;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Reads and changes the model server's per-agent prompt and sampling settings. The server's config file is the
/// source of truth (it persists each update); this tool reads the live config and posts changes to the server's admin
/// endpoint. "save" stages proposed prompts in the workspace for review and does not apply them.
/// </summary>
[ToolCategory("diagnostics")]
[McpServerToolType]
internal sealed class AgentConfigTools
{
    private const string AdminPath = "/admin/config";
    private const string StagedFolder = ".aidevhelpers";
    private const string StagedFile = "agent-prompts.json";

    /// <summary>Creates the HTTP client for the model server admin endpoint. Tests replace it.</summary>
    public static Func<HttpClient>? HttpFactory { get; set; }

    [McpServerTool]
    [SafeTool]
    [Description("Manage the model server's per-agent settings. action: get returns the live config (agents section); update changes one agent's systemPrompt, temperature or topP through the server's admin endpoint, and the server persists it; save stages proposed prompts in .aidevhelpers/agent-prompts.json under the workspace root for review without applying them.")]
    public async Task<string> AgentConfig(
        [Description("get, update or save")] string action,
        [Description("Agent type for update, for example code, debug or planning")] string? agentType = null,
        [Description("New system prompt for update")] string? systemPrompt = null,
        [Description("New temperature for update")] double? temperature = null,
        [Description("New topP for update")] double? topP = null,
        [Description("For save: JSON object mapping agent type to {systemPrompt, temperature, topP}")] string? proposalsJson = null,
        [Description("For save: full path of the workspace root folder")] string? workspaceRoot = null,
        CancellationToken ct = default)
    {
        try
        {
            return action?.Trim().ToLowerInvariant() switch
            {
                "get" => await GetAsync(ct),
                "update" => await UpdateAsync(agentType, systemPrompt, temperature, topP, ct),
                "save" => await SaveAsync(proposalsJson, workspaceRoot, ct),
                _ => Json(new { ok = false, error = Strings.Format("AgentConfigActionUnknown", action ?? string.Empty) }),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return Json(new { ok = false, error = Strings.Format("AgentConfigAdminFailed", ex.Message) });
        }
    }

    private static async Task<string> GetAsync(CancellationToken ct)
    {
        using HttpClient http = CreateClient();
        using HttpResponseMessage response = await http.GetAsync(AdminPath, ct);
        string body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            return Json(new { ok = false, error = Strings.Format("AgentConfigAdminFailed", body) });
        }

        JsonNode? root = JsonNode.Parse(body);
        JsonNode? agents = root?["agents"];
        return Json(new { ok = true, config = agents });
    }

    private static async Task<string> UpdateAsync(string? agentType, string? systemPrompt, double? temperature, double? topP, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(agentType))
        {
            return Json(new { ok = false, error = Strings.Get("AgentConfigAgentRequired") });
        }

        var changes = new List<(string Field, object Value)>();
        if (systemPrompt is not null)
        {
            changes.Add(("systemPrompt", systemPrompt));
        }

        if (temperature is not null)
        {
            changes.Add(("temperature", temperature.Value));
        }

        if (topP is not null)
        {
            changes.Add(("topP", topP.Value));
        }

        if (changes.Count == 0)
        {
            return Json(new { ok = false, error = Strings.Get("AgentConfigNothingToUpdate") });
        }

        using HttpClient http = CreateClient();
        var applied = new List<string>();
        foreach ((string field, object value) in changes)
        {
            string setting = $"agents.{agentType}.{field}";
            var payload = new { setting, value };
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await http.PostAsync(AdminPath, content, ct);
            string body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                return Json(new { ok = false, updated = applied, error = Strings.Format("AgentConfigAdminFailed", body) });
            }

            applied.Add(setting);
        }

        return Json(new { ok = true, updated = applied });
    }

    private static async Task<string> SaveAsync(string? proposalsJson, string? workspaceRoot, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
        {
            return Json(new { ok = false, error = Strings.Get("AgentConfigWorkspaceRequired") });
        }

        if (string.IsNullOrWhiteSpace(proposalsJson) || JsonNode.Parse(proposalsJson) is not JsonObject)
        {
            return Json(new { ok = false, error = Strings.Get("AgentConfigProposalsInvalid") });
        }

        string folder = Path.Combine(workspaceRoot, StagedFolder);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, StagedFile);
        await File.WriteAllTextAsync(path, proposalsJson, ct);
        return Json(new { ok = true, path });
    }

    private static HttpClient CreateClient()
    {
        if (HttpFactory is not null)
        {
            return HttpFactory();
        }

        return new HttpClient { BaseAddress = ModelServerAddress.Resolve() };
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
