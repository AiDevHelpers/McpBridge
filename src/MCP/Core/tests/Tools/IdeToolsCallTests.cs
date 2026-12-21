using System.Text.Json;

using Microsoft.Extensions.Options;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;

using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>
///     Calls every IDE and process tool with a solution path that no instance has open, and no real launch or
///     kill. Each one must report an error, which proves the call reaches the router or the guard and fails safely.
///     Routing to a live instance is covered by the live checks, not here.
/// </summary>
public sealed class IdeToolsCallTests
{
    private const string MissingSolution = @"C:\__aidevhelpers_no_such_dir__\Missing.sln";

    private static readonly FakeIdeBridge Bridge = new((_, _) => "{\"ok\":false,\"error\":\"No IDE instance has this solution open.\"}");

    private static readonly IdeTools Tools = new(Options.Create(new IdeToolsOptions()), Bridge);

    [Fact]
    public void IdeListInstances_ReturnsJson()
    {
        using var doc = JsonDocument.Parse(Tools.IdeListInstances());
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
    }

    [Fact(Timeout = 60000)]
    public async Task IdeSetStartupProject_GoesThroughTheBridgeWithTheTarget()
    {
        FakeIdeBridge bridge = new();
        var tools = new IdeTools(Options.Create(new IdeToolsOptions()), bridge);

        await tools.IdeSetStartupProject("App", MissingSolution, "VsCode", 4242);

        FakeBridgeCall call = Assert.Single(bridge.Calls);
        Assert.Equal(("setStartupProject", "VsCode", MissingSolution, 4242), (call.Action, call.Ide, call.SolutionPath, call.Pid));
        Assert.Contains("\"project\":\"App\"", call.Args, StringComparison.Ordinal);
    }

    [Fact]
    public void IdeListInstances_ReadsTheBridgesInstanceListing()
    {
        FakeIdeBridge bridge = new() { InstancesJson = "{\"ok\":true,\"instances\":[{\"pid\":7}]}" };
        var tools = new IdeTools(Options.Create(new IdeToolsOptions()), bridge);

        using var doc = JsonDocument.Parse(tools.IdeListInstances());

        Assert.Equal(7, doc.RootElement.GetProperty("instances")[0].GetProperty("pid").GetInt32());
    }

    [Fact(Timeout = 60000)]
    public async Task IdeSetStartupProject_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeSetStartupProject("Missing", MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeStartDebugging_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeStartDebugging(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeStopDebugging_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeStopDebugging(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeRunTests_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeRunTests(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeGetTestResults_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeGetTestResults(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeGetTestResults_DotnetTestMode_MissingSolution_ReportsError()
    {
        var tools = new IdeTools(Options.Create(new IdeToolsOptions { IdeTestRunMode = IdeTestRunService.DotnetTestMode }), Bridge);
        AssertNotOk(await tools.IdeGetTestResults(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeSearchOutput_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeSearchOutput("error", "Build", MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeClearOutput_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeClearOutput("Build", MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeFormatDocument_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeFormatDocument(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeBuild_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeBuild(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeGetBuildDiagnostics_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeGetBuildDiagnostics("all", MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeCodeCleanup_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeCodeCleanup(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeGetOutput_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeGetOutput("Build", 200, MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeGetLocals_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeGetLocals(100, MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeBridgeHealth_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeBridgeHealth(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeListConfigurations_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeListConfigurations(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeSetConfiguration_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeSetConfiguration("Debug", MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeClean_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeClean(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdePublish_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdePublish(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeKillProcess_UntrackedPid_ReportsError()
    {
        AssertNotOk(await Tools.IdeKillProcess(999, MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeLaunchInstance_MissingSolutionFile_ReportsError()
    {
        // LaunchAsync returns before it looks for or starts any IDE when the .sln file does not exist.
        AssertNotOk(await Tools.IdeLaunchInstance(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeKillInstance_NoInstance_ReportsError()
    {
        // KillAsync asks the router first; with no matching instance nothing is killed.
        AssertNotOk(await Tools.IdeKillInstance(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeKillInstance_UnknownInstancePid_ReportsErrorAndKillsNothing()
    {
        // An explicit instancePid that no running instance has must fail, not fall back to any instance on the solution.
        AssertNotOk(await Tools.IdeKillInstance(MissingSolution, instancePid: int.MaxValue));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeSetBreakpoint_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeSetBreakpoint(@"C:\__aidevhelpers_no_such_dir__\File.cs", 1, MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeRemoveBreakpoint_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeRemoveBreakpoint(@"C:\__aidevhelpers_no_such_dir__\File.cs", 1, MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeListBreakpoints_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeListBreakpoints(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeStep_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeStep("over", MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeGetDebugState_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeGetDebugState(MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeEvaluate_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeEvaluate("1 + 1", MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeAddWatch_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeAddWatch("x", MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeRemoveWatch_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeRemoveWatch("x", MissingSolution));
    }

    [Fact(Timeout = 60000)]
    public async Task IdeListWatches_NoInstance_ReportsError()
    {
        AssertNotOk(await Tools.IdeListWatches(MissingSolution));
    }

    private static void AssertNotOk(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean(), json);
    }
}
