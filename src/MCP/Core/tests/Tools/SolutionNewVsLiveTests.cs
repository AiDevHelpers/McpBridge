using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

// Needs a running Visual Studio 18 instance with no solution open (devenv /donotloadprojects). Run with:
// dotnet test --filter "Category=Manual"
public sealed class SolutionNewVsLiveTests
{
    [Fact(Timeout = 60000)]
    [Trait("Category", "Manual")]
    public async Task PlanAndConfirm_with_backend_vs_creates_a_slnx_in_the_empty_instance()
    {
        var root = Path.Combine(@"F:\aidevhelpers\scratch", "vs-plan-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        var planJson = await new ProjectTools(new AiDevHelpers.MCP.Core.Services.IdeInstanceBridge()).SolutionNewPlan(root, "VsPlanLive", null, "sln", "slnx", "vs");
        using var plan = JsonDocument.Parse(planJson);
        Assert.True(plan.RootElement.GetProperty("ok").GetBoolean(), planJson);
        Assert.Equal("vs", plan.RootElement.GetProperty("backend").GetString());

        var token = plan.RootElement.GetProperty("token").GetString()!;
        var confirmJson = await new ProjectTools(new AiDevHelpers.MCP.Core.Services.IdeInstanceBridge()).SolutionNewConfirm(root, token);
        using var confirm = JsonDocument.Parse(confirmJson);
        Assert.True(confirm.RootElement.GetProperty("ok").GetBoolean(), confirmJson);
        Assert.True(File.Exists(Path.Combine(root, "VsPlanLive.slnx")), "VsPlanLive.slnx was not written");
    }
}
