using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AiDevHelpers.Helpers.ModelServerHelper;
using AiDevHelpers.MCP.Core.Accuracy;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Reads and changes the model server's per-agent prompt and sampling settings. The server's config file is the
/// source of truth (it persists each update); this tool reads the live config and posts changes to the server's admin
/// endpoint. "save" stages proposed prompts in the workspace for review and does not apply them.
/// </summary>
[ToolCategory("diagnostics")]
[McpServerToolType]
internal sealed class AgentConfigTools(IOptions<ModelServerOptions> models)
{
    private const string AdminPath = "/admin/config";
    private const string StagedFolder = ".aidevhelpers";
    private const string StagedFile = "agent-prompts.json";
    private const string DraftModelType = "draft";
    private const int TestTimeoutSeconds = 120;

    private static readonly Lazy<ModelServerGenerator> SharedGenerator = new(() => ModelServerGenerator.CreateDefault());

    /// <summary>Creates the HTTP client for the model server admin endpoint. Tests replace it.</summary>
    public static Func<HttpClient>? HttpFactory { get; set; }

    /// <summary>Model call used by the test action (prompt, token) to reply text. Tests replace it; null uses the draft model type.</summary>
    public static Func<string, CancellationToken, Task<string>>? TestModelCall { get; set; }

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [SafeTool]
    [Description("Manage the model server's per-agent settings. action: get returns the live config (agents section); update changes one agent's systemPrompt, temperature or topP through the server's admin endpoint, and the server persists it; save stages proposed prompts in .aidevhelpers/agent-prompts.json under the workspace root for review without applying them; test asks the setup questions first, then (with confirmed true) scores accuracy cases generated from the workspace's .cs and .ts code on the draft model and returns a report.")]
    public async Task<string> AgentConfig(
        [Description("get, update, save or test")] string action,
        [Description("Agent type for update or test, for example code, debug or planning")] string? agentType = null,
        [Description("New system prompt for update")] string? systemPrompt = null,
        [Description("New temperature for update")] double? temperature = null,
        [Description("New topP for update")] double? topP = null,
        [Description("For save: JSON object mapping agent type to {systemPrompt, temperature, topP}")] string? proposalsJson = null,
        [Description("For save and test: full path of the workspace root folder")] string? workspaceRoot = null,
        [Description("For test: must be true to run; ask the user the setup questions first")] bool confirmed = false,
        [Description("For test: number of cases to run (default 10)")] int maxTests = 10,
        CancellationToken ct = default)
    {
        try
        {
            return action?.Trim().ToLowerInvariant() switch
            {
                "get" => await GetAsync(ct),
                "update" => await UpdateAsync(agentType, systemPrompt, temperature, topP, ct),
                "save" => await SaveAsync(proposalsJson, workspaceRoot, ct),
                "test" => await TestAsync(agentType, workspaceRoot, confirmed, maxTests, ct),
                _ => Json(new { ok = false, error = Strings.Format("AgentConfigActionUnknown", action ?? string.Empty) }),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return Json(new { ok = false, error = Strings.Format("AgentConfigAdminFailed", ex.Message) });
        }
    }

    private async Task<string> TestAsync(string? agentType, string? workspaceRoot, bool confirmed, int maxTests, CancellationToken ct)
    {
        string agent = string.IsNullOrWhiteSpace(agentType) ? "code" : agentType.Trim();
        if (!confirmed)
        {
            return Strings.Format(
                "AgentConfigTestSetup",
                agent,
                maxTests.ToString(CultureInfo.InvariantCulture),
                workspaceRoot ?? Strings.Get("AgentConfigTestRootNotSet"));
        }

        if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
        {
            return Json(new { ok = false, error = Strings.Get("AgentConfigWorkspaceRequired") });
        }

        List<AccuracyTestCase> cases = (await WorkspaceTestCaseScanner.ScanAsync(workspaceRoot, Math.Max(1, maxTests) * 3, ct))
            .Where(c => string.Equals(c.AgentType, agent, StringComparison.OrdinalIgnoreCase))
            .Take(Math.Max(1, maxTests))
            .ToList();
        if (cases.Count == 0)
        {
            return Strings.Get("AgentConfigTestNoCases");
        }

        Func<string, CancellationToken, Task<string>> call =
            TestModelCall ?? new Func<string, CancellationToken, Task<string>>(CallDraftModelAsync);
        AccuracyReport report = await AccuracyTestRunner.RunAsync(cases, workspaceRoot, agent, call, ct);
        return FormatReport(report);
    }

    private async Task<string> CallDraftModelAsync(string prompt, CancellationToken ct)
    {
        var route = ModelRouter.Resolve(DraftModelType, models.Value.ToRoutes());
        if (!route.Ok)
        {
            throw new InvalidOperationException(route.Error);
        }

        if (route.Target == ModelRouter.ChatTarget)
        {
            throw new InvalidOperationException(Strings.Get("AgentConfigTestNeedsRouter"));
        }

        ModelReply reply = await SharedGenerator.Value.GenerateAsync(route.Model!, prompt, null, TestTimeoutSeconds, ct);
        if (!reply.Ok)
        {
            throw new InvalidOperationException(reply.Error ?? Strings.Get("AgentConfigTestModelFailed"));
        }

        return reply.Text ?? string.Empty;
    }

    private static string FormatReport(AccuracyReport report)
    {
        var sb = new StringBuilder();
        _ = sb.AppendLine(Strings.Format("AgentConfigTestReportTitle", report.AgentType));
        _ = sb.AppendLine(Strings.Format("AgentConfigTestReportWorkspace", report.WorkspaceRoot));
        _ = sb.AppendLine(Strings.Format(
            "AgentConfigTestReportSummary",
            report.Passed.ToString(CultureInfo.InvariantCulture),
            report.Total.ToString(CultureInfo.InvariantCulture),
            report.PassRate.ToString("P0", CultureInfo.InvariantCulture),
            report.AverageScore.ToString("F2", CultureInfo.InvariantCulture),
            report.AverageLatency.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture)));
        _ = sb.AppendLine();

        if (report.ByCategory.Count > 0)
        {
            _ = sb.AppendLine(Strings.Get("AgentConfigTestReportCategories"));
            foreach ((string category, AccuracyCategoryStats stats) in report.ByCategory)
            {
                _ = sb.AppendLine(Strings.Format(
                    "AgentConfigTestReportCategory",
                    category,
                    stats.Passed.ToString(CultureInfo.InvariantCulture),
                    stats.Total.ToString(CultureInfo.InvariantCulture),
                    stats.AvgScore.ToString("F2", CultureInfo.InvariantCulture)));
            }

            _ = sb.AppendLine();
        }

        if (report.CommonFailures.Count > 0)
        {
            _ = sb.AppendLine(Strings.Get("AgentConfigTestReportMissingHeading"));
            foreach (KeyValuePair<string, int> missing in report.CommonFailures.Take(5))
            {
                _ = sb.AppendLine(Strings.Format(
                    "AgentConfigTestReportMissing", missing.Key, missing.Value.ToString(CultureInfo.InvariantCulture)));
            }

            _ = sb.AppendLine();
        }

        _ = sb.AppendLine(Strings.Get("AgentConfigTestReportResultsHeading"));
        foreach (AccuracyTestResult r in report.Results)
        {
            string verdict = Strings.Get(r.Passed ? "AgentConfigTestPassed" : "AgentConfigTestFailed");
            _ = sb.AppendLine(Strings.Format(
                "AgentConfigTestReportResult",
                verdict,
                r.Case.Category,
                r.Case.SourceFile,
                r.Score.ToString("F2", CultureInfo.InvariantCulture),
                ((long)r.Latency.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)));
            if (!r.Passed && r.Notes is not null)
            {
                _ = sb.AppendLine(Strings.Format("AgentConfigTestReportNote", r.Notes));
            }

            if (r.JudgeVerdict is not null)
            {
                _ = sb.AppendLine(Strings.Format("AgentConfigTestReportJudge", r.JudgeVerdict));
            }
        }

        _ = sb.AppendLine();
        _ = sb.AppendLine(Strings.Get("AgentConfigTestReportNext"));
        return sb.ToString().TrimEnd();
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
