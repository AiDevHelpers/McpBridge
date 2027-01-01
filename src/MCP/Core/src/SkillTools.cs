using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.MCP.Core;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>The embedded skills, served by name. Names are listed without text; a skill's text is read only when it is asked for.</summary>
internal static class SkillCatalog
{
    // implement-plan is not embedded: it comes from the spec-driven-dev plugin, so it is served only while that plugin is enabled.
    private static readonly string[] Skills = ["make-plan"];

    public static IReadOnlyList<string> Names => Skills;

    public static string Get(string name)
    {
        if (!Skills.Contains(name))
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Format("SkillUnknown", name, string.Join(", ", Skills)), known = Skills });
        }

        using var stream = typeof(SkillCatalog).Assembly.GetManifestResourceStream($"skills/{name}.md");
        if (stream is null)
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Format("SkillMissing", name), known = Skills });
        }

        using var reader = new StreamReader(stream);
        return JsonSerializer.Serialize(new { ok = true, name, text = reader.ReadToEnd() });
    }
}

[McpServerToolType]
[ToolCategory("planning")]
internal sealed class SkillTools
{
    [SafeTool]
    [McpServerTool(Name = "skill_get", ReadOnly = true), Description("Returns the text of one embedded skill by name (make-plan). Call it only when that skill is needed; an unknown name is refused and the known names are listed.")]
    public string Get([Description("Skill name: make-plan")] string name) => SkillCatalog.Get(name);
}
