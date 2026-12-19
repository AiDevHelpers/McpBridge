using ModelContextProtocol.Protocol;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// The IDE-specific tools (<c>ide_*</c>) are not offered to MCP clients. The code still runs them through <c>IIdeBridge</c>, so the preferred
/// IDE applies. A client calls the IDE-neutral name instead (build, run_tests, ...), which the same code path serves.
/// </summary>
public static class IdeToolVisibility
{
    private const string Prefix = "ide_";

    public static bool IsHidden(string? toolName) => toolName is not null && toolName.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Drops the IDE-specific tools from a <c>tools/list</c> result.</summary>
    public static void HideIde(ListToolsResult result)
    {
        for (var i = result.Tools.Count - 1; i >= 0; i--)
        {
            if (IsHidden(result.Tools[i].Name))
            {
                result.Tools.RemoveAt(i);
            }
        }
    }

    /// <summary>The refusal text for a call to a hidden tool, or null when the tool is offered.</summary>
    public static string? Refusal(string? toolName) => IsHidden(toolName) ? Strings.Format("IdeToolHidden", toolName!) : null;
}
