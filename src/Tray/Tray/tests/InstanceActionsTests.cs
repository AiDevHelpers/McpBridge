using System.Text.Json;
using AiDevHelpers.Bridge;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class InstanceActionsTests
{
    private static VsInstance Vs(int pid, string ide = "VisualStudio") =>
        new(pid, $"AiDevHelpers.VS.{pid}", @"C:\src\a\a.sln", DateTime.UtcNow, ide, []);

    private sealed class Recorder
    {
        public List<(string Action, string Args, int Pid)> Sent { get; } = [];
    }

    private static InstanceActions Make(Recorder rec, string debuggerMode, bool confirm, string reply = """{"ok":true,"result":{"applied":true}}""") =>
        new(
            send: (action, args, pid, ct) =>
            {
                rec.Sent.Add((action, JsonSerializer.Serialize(args), pid));
                return Task.FromResult(action == "debugState"
                    ? "{\"ok\":true,\"result\":{\"debugger_mode\":\"" + debuggerMode + "\"}}"
                    : reply);
            },
            confirm: (_) => Task.FromResult(confirm));

    // The close is refused while a debug session runs; nothing is sent to close the instance.
    [Fact]
    public async Task Close_IsRefusedWhileTheDebuggerIsRunning()
    {
        var rec = new Recorder();

        var result = await Make(rec, "dbgRunMode", confirm: true).CloseAsync(Vs(10), CancellationToken.None);

        Assert.Equal(ActionOutcome.Refused, result.Outcome);
        Assert.DoesNotContain(rec.Sent, s => s.Action == "closeSolution");
    }

    // A close sends closeSolution to that instance only, with save first and confirm.
    [Fact]
    public async Task Close_SendsCloseSolutionWithSaveFirstAndConfirmToThatPid()
    {
        var rec = new Recorder();

        var result = await Make(rec, "dbgDesignMode", confirm: true).CloseAsync(Vs(11), CancellationToken.None);

        Assert.Equal(ActionOutcome.Closed, result.Outcome);
        var close = Assert.Single(rec.Sent, s => s.Action == "closeSolution");
        Assert.Equal(11, close.Pid);
        Assert.Contains("\"saveFirst\":true", close.Args);
        Assert.Contains("\"confirm\":true", close.Args);
    }

    // A deny is a deny: nothing is sent to close the instance.
    [Fact]
    public async Task Close_DeniedLeavesTheInstanceUntouched()
    {
        var rec = new Recorder();

        var result = await Make(rec, "dbgDesignMode", confirm: false).CloseAsync(Vs(12), CancellationToken.None);

        Assert.Equal(ActionOutcome.Denied, result.Outcome);
        Assert.DoesNotContain(rec.Sent, s => s.Action == "closeSolution");
    }

    // A close also quits the window: the solution closes, then quitInstance runs on that pid.
    [Fact]
    public async Task Close_VisualStudioQuitsTheWindowAfterTheSolutionCloses()
    {
        var rec = new Recorder();

        var result = await Make(rec, "dbgDesignMode", confirm: true).CloseAsync(Vs(15), CancellationToken.None);

        Assert.Equal(ActionOutcome.Closed, result.Outcome);
        Assert.Equal(["debugState", "closeSolution", "quitInstance"], rec.Sent.Select(s => s.Action).ToArray());
        var quit = rec.Sent.Single(s => s.Action == "quitInstance");
        Assert.Equal(15, quit.Pid);
        Assert.Contains("\"confirm\":true", quit.Args);
    }

    // A VS Code row closes the same way: closeSolution, then quitInstance. Its debugState reply carries "mode", not "debugger_mode".
    [Fact]
    public async Task Close_VsCodeClosesTheFolderAndTheWindow()
    {
        var rec = new Recorder();
        var actions = new InstanceActions(
            send: (action, args, pid, ct) =>
            {
                rec.Sent.Add((action, JsonSerializer.Serialize(args), pid));
                return Task.FromResult(action == "debugState"
                    ? """{"ok":true,"result":{"mode":"none"}}"""
                    : """{"ok":true,"result":{"applied":true}}""");
            },
            confirm: (_) => Task.FromResult(true));

        var result = await actions.CloseAsync(Vs(13, "VsCode"), CancellationToken.None);

        Assert.Equal(ActionOutcome.Closed, result.Outcome);
        Assert.Equal(["debugState", "closeSolution", "quitInstance"], rec.Sent.Select(s => s.Action).ToArray());
    }

    // The solution closed but the window could not quit: the result says so, not a plain close.
    [Fact]
    public async Task Close_ReportsWhenTheSolutionClosedButTheWindowDidNotQuit()
    {
        var rec = new Recorder();
        var actions = new InstanceActions(
            send: (action, args, pid, ct) =>
            {
                rec.Sent.Add((action, JsonSerializer.Serialize(args), pid));
                return Task.FromResult(action switch
                {
                    "debugState" => """{"ok":true,"result":{"debugger_mode":"dbgDesignMode"}}""",
                    "quitInstance" => """{"ok":false,"error":"quit refused"}""",
                    _ => """{"ok":true,"result":{"applied":true}}""",
                });
            },
            confirm: (_) => Task.FromResult(true));

        var result = await actions.CloseAsync(Vs(16), CancellationToken.None);

        Assert.Equal(ActionOutcome.Failed, result.Outcome);
        Assert.Contains("quit refused", result.Message);
    }

    // A bridge error is reported as a failure, not thrown.
    [Fact]
    public async Task Close_ABridgeErrorIsAFailure()
    {
        var rec = new Recorder();
        var actions = Make(rec, "dbgDesignMode", confirm: true, reply: """{"ok":false,"error":"busy"}""");

        var result = await actions.CloseAsync(Vs(14), CancellationToken.None);

        Assert.Equal(ActionOutcome.Failed, result.Outcome);
        Assert.Contains("busy", result.Message);
    }
}
