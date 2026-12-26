using System.ComponentModel;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Context;

/// <summary>build_adaptive_context: plans which context segments to load for a prompt. Ported without the segment index for now.</summary>
[ToolCategory("code-index")]
[McpServerToolType]
internal sealed class AdaptiveContextTools(IContextSegmentSource source)
{
    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Plan which context segments to load for a prompt, within a token budget. Returns the segment list as path patterns.")]
    public async Task<string> BuildAdaptiveContext(
        [Description("User prompt to analyze")] string prompt,
        [Description("Token budget for segment selection (default 50000)")] int tokenBudget = 50000,
        CancellationToken ct = default)
    {
        if (!source.IsAvailable)
        {
            return Strings.Get("AdaptiveContextUnavailable");
        }

        IReadOnlyList<string> lines = await source.PlanAsync(prompt, tokenBudget, ct);
        return lines.Count == 0 ? Strings.Get("AdaptiveContextEmpty") : string.Join(Environment.NewLine, lines);
    }
}

