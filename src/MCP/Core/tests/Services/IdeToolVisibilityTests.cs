using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Protocol;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class IdeToolVisibilityTests
{
    [Theory]
    [InlineData("build")]
    [InlineData("run_tests")]
    [InlineData("get_build_diagnostics")]
    [InlineData("get_test_results")]
    [InlineData("go_to_definition")]
    [InlineData("find_all_references")]
    public void The_neutral_names_are_registered(string name) =>
        Assert.Contains(name, ToolCatalog.Names);

    [Fact]
    public void HideIde_leaves_out_every_ide_prefixed_tool_and_keeps_the_rest()
    {
        var result = new ListToolsResult
        {
            Tools = [new Tool { Name = "ide_list_documents" }, new Tool { Name = "build" }, new Tool { Name = "run_tests" }, new Tool { Name = "git_status" }],
        };

        IdeToolVisibility.HideIde(result);

        Assert.Equal(["build", "run_tests", "git_status"], result.Tools.Select(t => t.Name));
    }

    [Fact]
    public void A_call_to_a_hidden_ide_tool_is_refused_with_the_neutral_name_to_use()
    {
        var refusal = IdeToolVisibility.Refusal("ide_build");

        Assert.NotNull(refusal);
        Assert.Contains("build", refusal);
    }

    [Fact]
    public void A_call_to_a_visible_tool_is_not_refused()
    {
        Assert.Null(IdeToolVisibility.Refusal("build"));
        Assert.Null(IdeToolVisibility.Refusal("git_status"));
        Assert.Null(IdeToolVisibility.Refusal(null));
    }
}
