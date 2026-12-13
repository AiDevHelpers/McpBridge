using AiDevHelpers.Helpers.RoslynHelper;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AiDevHelpers.Helpers.RoslynHelper.Tests;

public class RoslynRequestHandlerTests
{
    private const string Solution = @"C:\repo\App.slnx";

    [Fact]
    public async Task Health_returns_ok_true_and_the_pid()
    {
        var handler = new RoslynRequestHandler(() => Solution);

        var reply = await handler.HandleLineAsync("{\"action\":\"health\"}");

        var doc = JObject.Parse(reply);
        Assert.True((bool)doc["ok"]!);
        Assert.Equal(Environment.ProcessId, (int)doc["pid"]!);
        Assert.Equal(Solution, (string?)doc["solutionPath"]);
    }

    [Fact]
    public async Task Unknown_action_returns_ok_false_with_message()
    {
        var handler = new RoslynRequestHandler(() => Solution);

        var reply = await handler.HandleLineAsync("{\"action\":\"nope\"}");

        var doc = JObject.Parse(reply);
        Assert.False((bool)doc["ok"]!);
        Assert.Equal("Unknown action: nope.", (string?)doc["error"]);
    }

    [Fact]
    public async Task Malformed_line_returns_ok_false()
    {
        var handler = new RoslynRequestHandler(() => Solution);

        var reply = await handler.HandleLineAsync("{not json");

        var doc = JObject.Parse(reply);
        Assert.False((bool)doc["ok"]!);
        Assert.False(string.IsNullOrWhiteSpace((string?)doc["error"]));
    }
}
