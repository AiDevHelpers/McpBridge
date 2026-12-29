using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Plugins;
using Xunit;
using Registered = AiDevHelpers.MCP.Core.Services.ToolDescriptor;

namespace AiDevHelpers.MCP.Core.Tests;

public sealed class PluginPolicyRowTests
{
    private static ToolPolicy Policy(string categories)
    {
        Assert.True(ToolPolicy.TryParse("{\"categories\":{" + categories + "}}", out var policy, out var problem));
        Assert.Null(problem);
        return policy!;
    }

    private static ToolRegistry Registry(ToolMode rowDefault)
    {
        var registry = new ToolRegistry([]);
        registry.Register("acme.x", [new Registered("x_do", "acme.x", DangerLevel.None, ToolMode.Allow) { Gates = [new("acme.x/wipe", rowDefault)] }]);
        return registry;
    }

    [Theory]
    [InlineData("\"acme.x\":\"allow\"", ToolMode.Allow, PolicyDecision.Allow)]
    [InlineData("\"acme.x\":\"allow\"", ToolMode.Request, PolicyDecision.Ask)]
    [InlineData("\"acme.x\":\"allow\",\"acme.x/wipe\":\"allow\"", ToolMode.Request, PolicyDecision.Allow)]
    [InlineData("\"acme.x\":\"allow\",\"acme.x/wipe\":\"deny\"", ToolMode.Allow, PolicyDecision.Refuse)]
    [InlineData("\"acme.x\":\"deny\",\"acme.x/wipe\":\"allow\"", ToolMode.Allow, PolicyDecision.Refuse)]
    public void ARowOnlyTightensThePluginsMode(string categories, ToolMode rowDefault, PolicyDecision expected) =>
        Assert.Equal(expected, Policy(categories).Decide("x_do", Registry(rowDefault)));

    [Theory]
    [InlineData(ToolMode.Allow, true)]
    [InlineData(ToolMode.Deny, false)]
    public void ARowOnAContractRefusesTheCall(ToolMode row, bool allowed)
    {
        var gate = new PluginContractGate(_ => ToolMode.Allow, _ => false, () => false, (_, _) => row);

        Assert.Equal(allowed, gate.Allow(new OperationApprovalRequest("acme.files.Read", "r", DangerLevel.None, "a.b", "acme.x")));
    }
}
