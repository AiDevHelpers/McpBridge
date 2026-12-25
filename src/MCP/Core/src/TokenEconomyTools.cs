using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Data.Core;
using AiDevHelpers.MCP.Core.Sessions;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Token measurement and the savings history recorded by session_snapshot.</summary>
[ToolCategory("token-economy")]
[McpServerToolType]
internal sealed class TokenEconomyTools(SavingsLedger savings)
{
    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Estimate the token cost of a piece of text and whether it is over a threshold. Pure calculation, no model call.")]
    public string TokenBudget(
        [Description("Text to measure")] string content,
        [Description("Token threshold to compare against; default 8000")] int threshold = 8000)
    {
        long tokens = TokenEstimate.Of(content);
        return JsonSerializer.Serialize(new
        {
            tokens,
            threshold,
            over_budget = tokens > threshold,
            pct_of_threshold = threshold > 0 ? (int)Math.Round(100.0 * tokens / threshold) : 0,
        });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Ranked savings per tool for one repo root over the last N days, with a worth-it verdict for each tool.")]
    public async Task<string> TokenSavingsReport(
        [Description("Full path of the repo root folder")] string root,
        [Description("Lookback window in days; default 7")] int sinceDays = 7,
        CancellationToken ct = default)
    {
        IReadOnlyList<SavingsAggregate> rows = await savings.GroupAsync(root, DateTime.UtcNow.AddDays(-sinceDays), ct);
        var results = rows.Select(r => Row(r, SavingsJudge.Judge(r)));
        return JsonSerializer.Serialize(new { since_days = sinceDays, ranked_by = "saved_tokens", results });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Worth-it verdict for one tool on one repo root: whether it saves enough tokens per call, quickly enough, to keep using.")]
    public async Task<string> WorthKeeping(
        [Description("Full path of the repo root folder")] string root,
        [Description("Tool name, for example session_snapshot")] string target,
        [Description("Lookback window in days; default 30")] int sinceDays = 30,
        CancellationToken ct = default)
    {
        IReadOnlyList<SavingsAggregate> rows = await savings.GroupAsync(root, DateTime.UtcNow.AddDays(-sinceDays), ct);
        SavingsAggregate? row = rows.FirstOrDefault(r => string.Equals(r.Name, target, StringComparison.Ordinal));
        if (row is null)
        {
            return JsonSerializer.Serialize(new { target, worth_it = (bool?)null, reason = Strings.Get("SavingsNoData") });
        }

        return JsonSerializer.Serialize(Row(row, SavingsJudge.Judge(row)));
    }

    private static object Row(SavingsAggregate r, SavingsVerdict verdict) => new
    {
        name = r.Name,
        calls = r.Calls,
        raw_tokens = r.RawTokens,
        distilled_tokens = r.DistilledTokens,
        saved_tokens = r.SavedTokens,
        pct_saved = r.PctSaved,
        avg_duration_ms = r.AvgDurationMs,
        worth_it = verdict.WorthIt,
        reason = verdict.Reason,
    };
}
