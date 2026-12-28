using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class SkillToolsTests
{
    [Fact]
    public void Get_returns_the_text_of_a_known_skill()
    {
        var json = JsonDocument.Parse(SkillCatalog.Get("make-plan")).RootElement;

        Assert.True(json.GetProperty("ok").GetBoolean());
        Assert.Contains("# Make a plan", json.GetProperty("text").GetString());
    }

    [Fact]
    public void Get_refuses_an_unknown_name_and_lists_the_known_ones()
    {
        var json = JsonDocument.Parse(SkillCatalog.Get("nope")).RootElement;
        var known = json.GetProperty("known").EnumerateArray().Select(e => e.GetString()).ToList();

        Assert.False(json.GetProperty("ok").GetBoolean());
        Assert.Contains("make-plan", known);
        Assert.Contains("implement-plan", known);
    }

    [Fact]
    public void Names_holds_names_only_so_no_skill_text_is_sent_until_called()
    {
        var names = SkillCatalog.Names;

        Assert.Equal(new[] { "implement-plan", "make-plan" }, names.Order().ToArray());
        Assert.All(names, name => Assert.DoesNotContain("# ", name));
    }
}
