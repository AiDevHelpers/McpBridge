using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class ApprovalTierTests
{
    private const string LowTool = "file_edit";
    private const string HighTool = "run_elevated_script";
    private const string OutsidePath = "{\"path\":\"C:\\\\Windows\\\\x.txt\"}";

    [Fact]
    public void ALowToolOutsideTheRootsDoesNotAsk()
    {
        Assert.Equal(DangerLevel.Low, ToolClassification.LevelOf(LowTool));
        Assert.False(ApprovalGate.ShouldAsk(LowTool, OutsidePath));
    }

    [Fact]
    public void ASafePlanToolDoesNotAsk()
    {
        Assert.Equal(DangerLevel.None, ToolClassification.LevelOf("plan"));
        Assert.False(ApprovalGate.ShouldAsk("plan", "{\"root\":\"F:\\\\source\\\\McpBridge\",\"action\":\"review\"}"));
    }

    [Fact]
    public void AHighToolAlwaysAsks()
    {
        Assert.True(ToolClassification.LevelOf(HighTool) >= DangerLevel.High);
        Assert.True(ApprovalGate.ShouldAsk(HighTool, "{}"));
    }

    [Fact]
    public void ASafeToolNeverAsks()
    {
        Assert.False(ApprovalGate.ShouldAsk("server_control_status", "{}"));
    }
}
