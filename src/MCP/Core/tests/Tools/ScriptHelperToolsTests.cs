using AiDevHelpers.Helpers.GateHelper;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class ScriptHelperToolsTests
{
    private sealed class FakeElevRunner : IElevRunner
    {
        public int Calls { get; private set; }
        public string? ProjectRoot { get; private set; }
        public string? Script { get; private set; }
        public IReadOnlyList<string>? Args { get; private set; }
        public ElevRunResult Result { get; set; } = new(0, "hello");
        public Exception? Throw { get; set; }

        public Task<ElevRunResult> RunAsync(string projectRoot, string script, IReadOnlyList<string> args, CancellationToken ct)
        {
            Calls++;
            ProjectRoot = projectRoot;
            Script = script;
            Args = args;
            if (Throw is not null) throw Throw;
            return Task.FromResult(Result);
        }
    }

    [Fact(Timeout = 60000)]
    public async Task Run_passes_the_project_script_and_arguments_to_elev()
    {
        var runner = new FakeElevRunner();
        var tools = new ScriptHelperTools(runner);

        var text = await tools.RunElevatedScript(@"C:\repo", "scripts/debug/attach.ps1", new[] { "-Port", "5000" });

        Assert.Equal(1, runner.Calls);
        Assert.Equal(@"C:\repo", runner.ProjectRoot);
        Assert.Equal("scripts/debug/attach.ps1", runner.Script);
        Assert.Equal(new[] { "-Port", "5000" }, runner.Args);
        Assert.Contains("exit 0", text);
        Assert.Contains("hello", text);
    }

    [Fact(Timeout = 60000)]
    public async Task A_nonzero_exit_code_and_output_are_returned()
    {
        var runner = new FakeElevRunner { Result = new ElevRunResult(7, "partial") };
        var tools = new ScriptHelperTools(runner);

        var text = await tools.RunElevatedScript(@"C:\repo", "scripts/debug/a.ps1");

        Assert.Contains("exit 7", text);
        Assert.Contains("partial", text);
    }

    [Fact(Timeout = 60000)]
    public async Task A_missing_script_is_rejected_before_elev_runs()
    {
        var runner = new FakeElevRunner();
        var tools = new ScriptHelperTools(runner);

        var text = await tools.RunElevatedScript(@"C:\repo", "  ");

        Assert.StartsWith("Error:", text);
        Assert.Equal(0, runner.Calls);
    }

    [Fact(Timeout = 60000)]
    public async Task A_failure_to_start_elev_is_returned_as_error_text()
    {
        var runner = new FakeElevRunner { Throw = new InvalidOperationException("scripthelper.exe not found") };
        var tools = new ScriptHelperTools(runner);

        var text = await tools.RunElevatedScript(@"C:\repo", "scripts/debug/a.ps1");

        Assert.Contains("scripthelper.exe not found", text);
    }

    private sealed class FakeGateRunner : IGateRunner
    {
        public int Calls { get; private set; }

        public Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult((0, "raw"));
        }
    }

    [Fact(Timeout = 60000)]
    public async Task Gate_tpm_step_runs_through_the_broker_not_a_raw_process()
    {
        var steps = GatePlanner.FromReference("```gate\npwsh -NoProfile -File scripts/gate-tpm.ps1\n```\n");
        var inner = new FakeGateRunner();
        var elev = new FakeElevRunner();

        var results = await GateRunner.RunAsync(steps, @"F:\scratch\gate-fixture", new GateStepRouter(inner, elev));

        Assert.Equal(0, inner.Calls);
        Assert.Equal(1, elev.Calls);
        Assert.Equal("scripts/gate-tpm.ps1", elev.Script);
        Assert.Equal(new[] { "-Root", @"F:\scratch\gate-fixture" }, elev.Args);
        Assert.True(results[0].Passed);
    }

    [Fact(Timeout = 60000)]
    public async Task Ordinary_gate_step_still_runs_as_a_plain_process()
    {
        var steps = GatePlanner.FromReference("```gate\ndotnet build\n```\n");
        var inner = new FakeGateRunner();
        var elev = new FakeElevRunner();

        var results = await GateRunner.RunAsync(steps, @"F:\scratch\gate-fixture", new GateStepRouter(inner, elev));

        Assert.Equal(1, inner.Calls);
        Assert.Equal(0, elev.Calls);
        Assert.True(results[0].Passed);
    }
}
