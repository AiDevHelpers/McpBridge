using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class HelpToolsTests
{
    [Fact]
    public void Help_lists_the_tools_the_host_registers()
    {
        using JsonDocument doc = JsonDocument.Parse(new HelpTools().Help());

        var names = doc.RootElement.GetProperty("tools").EnumerateArray()
            .Select(t => t.GetProperty("name").GetString())
            .ToHashSet();
        Assert.Contains("session_snapshot", names);
        Assert.Contains("index_repo", names);
        Assert.Equal(ToolCatalog.Names.Count(), names.Count);
    }

    [Fact]
    public void Help_filters_by_category()
    {
        using JsonDocument doc = JsonDocument.Parse(new HelpTools().Help("token-economy"));

        var rows = doc.RootElement.GetProperty("tools").EnumerateArray().ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal("token-economy", r.GetProperty("category").GetString()));
    }

    [Fact]
    public void Help_reports_an_unknown_category()
    {
        using JsonDocument doc = JsonDocument.Parse(new HelpTools().Help("no-such-category"));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }
}
