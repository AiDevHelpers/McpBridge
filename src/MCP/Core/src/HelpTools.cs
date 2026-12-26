using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Lists the tools this host registers, with their categories. Built from the tool catalog, not a separate list.</summary>
[ToolCategory("diagnostics")]
[McpServerToolType]
internal sealed class HelpTools
{
    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("List the tools this server registers with their categories. Pass a category to list only its tools.")]
    public string Help(
        [Description("A category name such as token-economy or code-index; omit to list all")] string? category = null)
    {
        if (category is not null && !ToolCatalog.Categories.Contains(category, StringComparer.Ordinal))
        {
            return JsonSerializer.Serialize(new
            {
                ok = false,
                error = Strings.Format("HelpUnknownCategory", category, string.Join(", ", ToolCatalog.Categories)),
            });
        }

        var tools = ToolCatalog.Names
            .Select(name => new { name, category = ToolCatalog.CategoryOf(name) })
            .Where(t => category is null || string.Equals(t.category, category, StringComparison.Ordinal))
            .OrderBy(t => t.category, StringComparer.Ordinal)
            .ThenBy(t => t.name, StringComparer.Ordinal)
            .ToList();
        var plugins = ToolRegistry.Default.Plugins
            .Select(p => new { name = p.Name, state = p.State, reason = p.Reason, devMode = p.DevMode })
            .ToList();
        return plugins.Count == 0
            ? JsonSerializer.Serialize(new { ok = true, count = tools.Count, tools })
            : JsonSerializer.Serialize(new { ok = true, count = tools.Count, tools, plugins });
    }
}
