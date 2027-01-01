using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Plugins;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

public sealed class HostContractGateTests
{
    private const string Elevation = "aidevhelpers.elevation";
    private const string Model = "aidevhelpers.model";

    /// <summary>A gate whose caller has <paramref name="caller"/> mode; the per-service items come from <paramref name="items"/>.</summary>
    private static PluginContractGate Gate(ToolMode? caller, Dictionary<string, ToolMode>? items = null, bool dev = false, bool strict = false) =>
        new(
            _ => caller,
            _ => dev,
            () => strict,
            (_, contract) => items is not null && items.TryGetValue(contract, out var mode) ? mode : caller ?? ToolMode.Deny);

    [Fact]
    public void AnAllowedCallerAndAnAllowedItemRunTheHostCallWithoutAsking()
    {
        var gate = Gate(ToolMode.Allow, new() { [Elevation] = ToolMode.Allow });

        Assert.True(gate.AllowHost("acme.files", Elevation));
    }

    [Fact]
    public void ADeniedServiceItemRefusesTheCall()
    {
        var gate = Gate(ToolMode.Allow, new() { [Elevation] = ToolMode.Deny });

        Assert.False(gate.AllowHost("acme.files", Elevation));
    }

    [Fact]
    public void ADeniedCallerRefusesEvenWithAnAllowedItem()
    {
        var gate = Gate(ToolMode.Deny, new() { [Elevation] = ToolMode.Allow });

        Assert.False(gate.AllowHost("acme.files", Elevation));
    }

    [Fact]
    public void ARequestItemNeedsAPersonAndWithoutAChannelIsRefused()
    {
        // No approval scope is running, so nobody can be asked: the call is refused, not allowed.
        var gate = Gate(ToolMode.Allow, new() { [Elevation] = ToolMode.Request });

        Assert.False(gate.AllowHost("acme.files", Elevation));
    }

    [Fact]
    public void ARequestCallerNeedsAPersonAndWithoutAChannelIsRefused()
    {
        var gate = Gate(ToolMode.Request, new() { [Elevation] = ToolMode.Allow });

        Assert.False(gate.AllowHost("acme.files", Elevation));
    }

    [Fact]
    public void ADevPluginIsAskedEvenWithAnAllowedItemAndWithoutAChannelIsRefused()
    {
        var gate = Gate(ToolMode.Allow, new() { [Elevation] = ToolMode.Allow }, dev: true);

        Assert.False(gate.AllowHost("acme.files", Elevation));
    }

    [Fact]
    public void AStrictPolicyAsksAndWithoutAChannelIsRefused()
    {
        var gate = Gate(ToolMode.Allow, new() { [Elevation] = ToolMode.Allow }, strict: true);

        Assert.False(gate.AllowHost("acme.files", Elevation));
    }

    [Fact]
    public void EachServiceItemIsIndependent()
    {
        // Denying elevation must not stop model access for the same plugin.
        var gate = Gate(ToolMode.Allow, new() { [Elevation] = ToolMode.Deny, [Model] = ToolMode.Allow });

        Assert.False(gate.AllowHost("acme.files", Elevation));
        Assert.True(gate.AllowHost("acme.files", Model));
    }

    [Fact]
    public void AnItemCanOnlyTightenTheCaller()
    {
        // The item is Allow, the caller is Deny: the stricter wins, so the call is refused.
        var gate = Gate(ToolMode.Deny, new() { [Model] = ToolMode.Allow });

        Assert.False(gate.AllowHost("acme.files", Model));
    }
}
