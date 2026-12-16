using AiDevHelpers.Helpers.RoslynHelper;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AiDevHelpers.Helpers.RoslynHelper.Tests;

public class LoadSolutionActionTests
{
    [Fact]
    public async Task loadSolution_request_returns_ok_and_one_entry_per_project()
    {
        using var fixture = FixtureCopy.Create();
        var handler = new RoslynRequestHandler(() => fixture.SolutionPath);
        var request = JsonConvert.SerializeObject(new { action = "loadSolution", args = new { solutionPath = fixture.SolutionPath } });

        var reply = await handler.HandleLineAsync(request);

        var doc = JObject.Parse(reply);
        Assert.True((bool)doc["ok"]!);
        var projects = doc["result"]!["projects"]!.Children().ToList();
        Assert.Equal(3, projects.Count);
        Assert.Equal(2, projects.Count(p => (bool)p["ok"]!));
        var failed = projects.Single(p => !(bool)p["ok"]!);
        Assert.False(string.IsNullOrWhiteSpace((string?)failed["error"]));
    }
}
