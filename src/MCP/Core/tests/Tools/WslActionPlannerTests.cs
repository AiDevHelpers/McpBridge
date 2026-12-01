using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>Parsing only: no model is called, so the tests need no router.</summary>
public sealed class WslActionPlannerTests
{
    [Fact]
    public void Read_only_run_needs_no_confirmation()
    {
        WslActionPlan? plan = WslActionPlanner.Parse("{\"action\":\"run\",\"command\":\"df -h\",\"packages\":[],\"explanation\":\"disk\",\"needsConfirmation\":false}");

        Assert.NotNull(plan);
        Assert.Equal(WslActionKind.RunCommand, plan!.Kind);
        Assert.False(plan.RequiresConfirmation);
        Assert.Null(plan.Warning);
    }

    [Fact]
    public void Apt_install_always_needs_confirmation_even_if_model_says_no()
    {
        WslActionPlan? plan = WslActionPlanner.Parse("{\"action\":\"apt-install\",\"command\":\"\",\"packages\":[\"ripgrep\"],\"explanation\":\"install\",\"needsConfirmation\":false}");

        Assert.Equal(WslActionKind.AptInstall, plan!.Kind);
        Assert.Equal(["ripgrep"], plan.Packages);
        Assert.True(plan.RequiresConfirmation);
    }

    [Fact]
    public void Mutating_command_is_gated_and_warned_when_model_marks_it_safe()
    {
        WslActionPlan? plan = WslActionPlanner.Parse("{\"action\":\"run\",\"command\":\"rm -rf /tmp/x\",\"packages\":[],\"explanation\":\"x\",\"needsConfirmation\":false}");

        Assert.True(plan!.RequiresConfirmation);
        Assert.NotNull(plan.Warning);
    }

    [Fact]
    public void Fenced_reply_is_parsed()
    {
        WslActionPlan? plan = WslActionPlanner.Parse("```json\n{\"action\":\"run\",\"command\":\"uname -a\",\"packages\":[],\"explanation\":\"k\",\"needsConfirmation\":false}\n```");

        Assert.Equal(WslActionKind.RunCommand, plan!.Kind);
        Assert.Equal("uname -a", plan.Command);
    }

    [Fact]
    public void Prose_without_json_is_unparseable()
    {
        Assert.Null(WslActionPlanner.Parse("I would run ls."));
    }

    [Fact]
    public void Unknown_action_with_no_command_is_unknown()
    {
        WslActionPlan? plan = WslActionPlanner.Parse("{\"action\":\"unknown\",\"command\":\"\",\"packages\":[],\"explanation\":\"cannot\",\"needsConfirmation\":false}");

        Assert.Equal(WslActionKind.Unknown, plan!.Kind);
    }
}

