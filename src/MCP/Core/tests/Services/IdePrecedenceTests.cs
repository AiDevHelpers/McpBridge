using AiDevHelpers.Helpers.FileEditHelper;
using AiDevHelpers.IdeHelpers.Core;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class IdePrecedenceTests
{
    private const string Sln = @"F:\source\app\app.sln";
    private const string Other = @"F:\source\other\other.sln";
    private const string VS = "VisualStudio";
    private const string Code = "VsCode";

    private static VsInstance Inst(int pid, string ide, string? solution) =>
        new(pid, "pipe" + pid, solution, DateTime.UtcNow, ide, Array.Empty<string>());

    private static IdeRoute Decide(string? ide = null, int? pid = null, string? preferred = null, params VsInstance[] running) =>
        IdePrecedence.Decide(Sln, ide, pid, preferred, running);

    // (1) explicit pid
    [Fact]
    public void A_pid_that_holds_the_solution_wins()
    {
        var r = Decide(pid: 10, running: [Inst(10, VS, Sln), Inst(11, VS, Sln)]);

        Assert.Equal(IdeRouteStatus.Ok, r.Status);
        Assert.Equal(Sln, r.SolutionPath);
    }

    [Fact]
    public void A_pid_and_ide_that_disagree_refuse()
    {
        var r = Decide(ide: Code, pid: 10, running: [Inst(10, VS, Sln)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    [Fact]
    public void A_dead_pid_refuses()
    {
        var r = Decide(pid: 99, running: [Inst(10, VS, Sln)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    [Fact]
    public void A_pid_on_a_window_without_the_solution_refuses()
    {
        var r = Decide(pid: 10, running: [Inst(10, Code, Other)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    // (2) explicit ide
    [Fact]
    public void An_explicit_ide_with_no_running_instance_refuses()
    {
        var r = Decide(ide: Code, running: [Inst(10, VS, Sln)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    [Fact]
    public void An_explicit_ide_with_one_instance_holding_the_solution_routes_to_it()
    {
        var r = Decide(ide: VS, running: [Inst(10, VS, Sln)]);

        Assert.Equal(IdeRouteStatus.Ok, r.Status);
    }

    [Fact]
    public void An_explicit_ide_with_two_instances_holding_the_solution_refuses()
    {
        var r = Decide(ide: VS, running: [Inst(10, VS, Sln), Inst(11, VS, Sln)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    [Fact]
    public void An_explicit_ide_whose_running_instances_lack_the_solution_refuses()
    {
        var r = Decide(ide: VS, running: [Inst(10, VS, Other)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    // (3) preference set
    [Fact]
    public void A_preferred_ide_holding_the_solution_routes_to_it()
    {
        var r = Decide(preferred: VS, running: [Inst(10, VS, Sln), Inst(11, Code, Sln)]);

        Assert.Equal(IdeRouteStatus.Ok, r.Status);
        Assert.Equal(10, r.Pid);
    }

    [Fact]
    public void Two_preferred_ide_instances_holding_the_solution_refuse()
    {
        var r = Decide(preferred: VS, running: [Inst(10, VS, Sln), Inst(11, VS, Sln)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    [Fact]
    public void A_preferred_ide_open_without_the_solution_refuses()
    {
        var r = Decide(preferred: VS, running: [Inst(10, VS, Other), Inst(11, Code, Sln)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    [Fact]
    public void A_preferred_ide_not_open_launches_it_even_when_the_other_ide_holds_the_solution()
    {
        var r = Decide(preferred: VS, running: [Inst(11, Code, Sln)]);

        Assert.Equal(IdeRouteStatus.LaunchRequired, r.Status);
        Assert.Equal(VS, r.Ide);
        Assert.Equal(Sln, r.SolutionPath);
    }

    [Fact]
    public void A_preferred_ide_not_open_and_no_instances_launches_it()
    {
        var r = Decide(preferred: Code);

        Assert.Equal(IdeRouteStatus.LaunchRequired, r.Status);
        Assert.Equal(Code, r.Ide);
    }

    [Fact]
    public void An_invalid_preference_value_refuses()
    {
        var r = Decide(preferred: "vscode-insiders", running: [Inst(10, VS, Sln)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    // (4) no preference
    [Fact]
    public void Without_a_preference_one_instance_holding_the_solution_routes_to_it()
    {
        var r = Decide(running: [Inst(10, VS, Sln), Inst(11, Code, Other)]);

        Assert.Equal(IdeRouteStatus.Ok, r.Status);
        Assert.Equal(10, r.Pid);
    }

    [Fact]
    public void Without_a_preference_two_instances_holding_the_solution_refuse()
    {
        var r = Decide(running: [Inst(10, VS, Sln), Inst(11, Code, Sln)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    [Fact]
    public void Without_a_preference_one_instance_without_the_solution_refuses()
    {
        var r = Decide(running: [Inst(10, VS, Other)]);

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    [Fact]
    public void Without_a_preference_and_nothing_open_refuses_and_does_not_launch()
    {
        var r = Decide();

        Assert.Equal(IdeRouteStatus.Refused, r.Status);
    }

    // Each refusal or launch has a reason, and a launch names the IDE it would start.
    [Fact]
    public void A_refusal_carries_a_reason()
    {
        var r = Decide(pid: 99, running: [Inst(10, VS, Sln)]);

        Assert.False(string.IsNullOrWhiteSpace(r.Error));
    }
}
