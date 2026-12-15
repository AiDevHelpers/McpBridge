using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class PlanToolsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "plan-tools-tests", Guid.NewGuid().ToString("N"));

    public PlanToolsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private const string Units = "[{\"title\":\"Settings\",\"body\":\"Add the key.\"},{\"title\":\"Registry\",\"body\":\"Add the store.\"}]";

    private JsonElement Call(string action, string name = "repo-management", string? title = null, string? units = null, int unit = 0, string? status = null)
    {
        var json = PlanTools.Plan(_root, action, name, title, units, unit, status);
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    [Fact]
    public void Create_writes_the_plan_with_every_unit_pending()
    {
        var result = Call("create", title: "Repo management", units: Units);

        Assert.True(result.GetProperty("ok").GetBoolean());
        var text = File.ReadAllText(Path.Combine(_root, "docs", "plans", "repo-management.md"));
        Assert.Contains("# Repo management", text);
        Assert.Contains("### Unit 1: Settings", text);
        Assert.Contains("### Unit 2: Registry", text);
        Assert.Equal(2, text.Split("Status: pending").Length - 1);
    }

    [Fact]
    public void Create_refuses_a_plan_that_already_exists()
    {
        Call("create", title: "First", units: Units);

        var again = Call("create", title: "Second", units: Units);

        Assert.False(again.GetProperty("ok").GetBoolean());
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("a/b")]
    [InlineData("")]
    [InlineData("Upper")]
    public void Create_refuses_a_name_that_is_not_a_plain_slug(string name)
    {
        var result = Call("create", name: name, title: "T", units: Units);

        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.False(File.Exists(Path.Combine(_root, "docs", "plans", name + ".md")));
    }

    [Fact]
    public void Read_returns_each_unit_with_its_status()
    {
        Call("create", title: "Repo management", units: Units);

        var result = Call("read");

        Assert.True(result.GetProperty("ok").GetBoolean());
        var units = result.GetProperty("units");
        Assert.Equal(2, units.GetArrayLength());
        Assert.Equal("Settings", units[0].GetProperty("title").GetString());
        Assert.Equal("pending", units[0].GetProperty("status").GetString());
    }

    [Fact]
    public void Set_status_changes_only_the_named_unit()
    {
        Call("create", title: "Repo management", units: Units);

        var result = Call("set_status", unit: 1, status: "done");

        Assert.True(result.GetProperty("ok").GetBoolean());
        var units = Call("read").GetProperty("units");
        Assert.Equal("done", units[0].GetProperty("status").GetString());
        Assert.Equal("pending", units[1].GetProperty("status").GetString());
    }

    [Fact]
    public void Set_status_refuses_a_unit_that_does_not_exist_or_an_unknown_status()
    {
        Call("create", title: "Repo management", units: Units);

        Assert.False(Call("set_status", unit: 9, status: "done").GetProperty("ok").GetBoolean());
        Assert.False(Call("set_status", unit: 1, status: "maybe").GetProperty("ok").GetBoolean());
    }
}