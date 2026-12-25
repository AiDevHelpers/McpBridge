using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class CallToolStagesTests
{
    [Fact]
    public void TheStagesRunInThePinnedOrder()
    {
        // Server control and policy refuse first; the toolset lock must run before routing and before the file_edit root is injected;
        // approval reads the injected root; the tool runs; then warnings, plan tokens and token-budget fitting shape the result.
        Assert.Equal(
            ["server-control", "policy", "token-ownership", "toolset-lock", "toolset-routing", "file-edit-root", "approval", "tool", "lock-warnings", "plan-ownership", "format"],
            CallToolStages.Names);
    }
}
