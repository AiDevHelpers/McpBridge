using System.Reflection;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class ToolRegistryTests
{
    [McpServerToolType, ToolCategory("other")]
    private sealed class NoDescriptor
    {
        [McpServerTool(Name = "reg_no_descriptor")]
        public string Run() => "x";
    }

    [McpServerToolType, ToolCategory("other")]
    private sealed class Described
    {
        [McpServerTool(Name = "reg_described_high"), DangerousTool(DangerLevel.High)]
        public string Run() => "x";

        [McpServerTool(Name = "reg_described_safe"), SafeTool]
        public string Read() => "x";
    }

    [McpServerToolType, ToolCategory("other")]
    private sealed class Collider
    {
        [McpServerTool(Name = "build"), SafeTool]
        public string Run() => "x";
    }

    [Fact]
    public void ABuiltInToolHasADescriptorWithItsLevelAndCategory()
    {
        var build = ToolRegistry.Default.Find("build");

        Assert.NotNull(build);
        Assert.Equal(DangerLevel.Low, build!.Level);
        Assert.Equal("build-test", build.Category);
        Assert.Equal(ToolMode.Allow, build.DefaultMode);
    }

    [Fact]
    public void EveryBuiltInToolHasAnExplicitSafeOrDangerousDescriptor()
    {
        // Scan throws for a tool with neither attribute, so reaching here with tools means every one is described.
        Assert.True(ToolRegistry.Default.All.Count > 200);
    }

    [Fact]
    public void ScanRefusesAToolWithoutADescriptor() =>
        Assert.Throws<InvalidOperationException>(() => ToolRegistry.Scan([typeof(NoDescriptor)]));

    [Fact]
    public void ScanReadsLevelAndCategoryFromTheAttributes()
    {
        var tools = ToolRegistry.Scan([typeof(Described)]).ToDictionary(d => d.Name);

        Assert.Equal(DangerLevel.High, tools["reg_described_high"].Level);
        Assert.Equal(DangerLevel.None, tools["reg_described_safe"].Level);
        Assert.Equal("other", tools["reg_described_safe"].Category);
    }

    [Fact]
    public void AnUnknownNameRequiresApprovalAndAKnownSafeOneDoesNot()
    {
        Assert.True(ToolClassification.RequiresApproval("not_a_registered_tool"));
        Assert.False(ToolClassification.RequiresApproval("plan"));
        Assert.False(ToolClassification.RequiresApproval(null));
    }

    [Fact]
    public void RegisteringAPluginKeepsBuiltInNamesReservedAndRefusesDuplicates()
    {
        var registry = new ToolRegistry(ToolRegistry.Default.All);
        var pluginTools = ToolRegistry.Scan([typeof(Described)]);

        Assert.Equal(RegistrationResult.Registered, registry.Register("acme.demo", pluginTools));
        Assert.Equal("acme.demo", registry.Find("reg_described_high")!.Category);
        Assert.Equal(DangerLevel.High, registry.Find("reg_described_high")!.Level);
        Assert.Equal(RegistrationResult.RejectedDuplicateName, registry.Register("acme.other", pluginTools));
        Assert.Equal(RegistrationResult.RejectedBuiltInName, registry.Register("acme.bad", ToolRegistry.Scan([typeof(Collider)])));
        Assert.Equal(DangerLevel.Low, registry.Find("build")!.Level);
    }

    [Fact]
    public void ThePolicyParserAcceptsARegisteredPluginIdAsACategory()
    {
        var registry = new ToolRegistry(ToolRegistry.Default.All);
        registry.Register("acme.demo", ToolRegistry.Scan([typeof(Described)]));

        Assert.True(ToolPolicy.TryParse("{\"categories\":{\"acme.demo\":\"deny\"}}", registry, out var policy, out var problem));
        Assert.Null(problem);
        Assert.Equal(PolicyDecision.Refuse, policy!.Decide("reg_described_high", registry));
    }

    private static ToolRegistry WithPlugin()
    {
        var registry = new ToolRegistry(ToolRegistry.Default.All);
        registry.Register("acme.demo", ToolRegistry.Scan([typeof(Described)]));
        return registry;
    }

    [Theory]
    [InlineData("""{"categories":{}}""", PolicyDecision.Refuse)]
    [InlineData("""{"categories":{"acme.demo":"allow"}}""", PolicyDecision.Allow)]
    [InlineData("""{"categories":{"acme.demo":"request"}}""", PolicyDecision.Ask)]
    [InlineData("""{"categories":{"acme.demo":"deny"}}""", PolicyDecision.Refuse)]
    public void APluginToolNeedsItsOwnPolicyEntry(string json, PolicyDecision expected)
    {
        var registry = WithPlugin();
        Assert.True(ToolPolicy.TryParse(json, registry, out var policy, out _));

        Assert.Equal(expected, policy!.Decide("reg_described_high", registry));
    }

    [Fact]
    public void APluginToolIsRefusedWithoutAPolicyFileOrWithAnUnreadableOne()
    {
        var registry = WithPlugin();

        Assert.Equal(PolicyDecision.Refuse, ToolPolicy.Defaults.Decide("reg_described_high", registry));
        Assert.Equal(PolicyDecision.Refuse, ToolPolicy.Strict.Decide("reg_described_high", registry));
    }

    [Fact]
    public void APluginEntryReadBeforeThePluginRegisteredStillCounts()
    {
        var registry = new ToolRegistry(ToolRegistry.Default.All);
        Assert.True(ToolPolicy.TryParse("""{"categories":{"acme.demo":"allow"}}""", registry, out var policy, out var problem));
        registry.Register("acme.demo", ToolRegistry.Scan([typeof(Described)]));

        Assert.Null(problem);
        Assert.Equal(PolicyDecision.Allow, policy!.Decide("reg_described_high", registry));
    }
}

public sealed class ToolRegistryDuplicateTests
{
    [Fact]
    public void OnlyTheKnownToolNamesAreDeclaredTwice()
    {
        // Known today: IdeTools and TestingTools both declare run_tests; DiffSummarizeTools and SourceControlTools both declare diff_summarize.
        // Fixing them is out of scope for the registry refactor; a new clash must fail here.
        Assert.Equal(["diff_summarize", "run_tests"], ToolRegistry.Default.Duplicates);
    }
}
