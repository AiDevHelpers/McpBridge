using AiDevHelpers.Common;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>What the focus tool does with an instance: focus it, or ask the user first because it is unresponsive.</summary>
internal enum IdeFocusDecision
{
    Focus,
    AskUser,
}

/// <summary>
/// Resets a Visual Studio instance that has stopped answering its UI thread. The instance's own watchdog reports the hang through
/// its health reply. The reset itself is a kill, so it needs an explicit confirm: without it, nothing changes.
/// </summary>
[ToolCategory("process-exec")]
[McpServerToolType]
internal sealed class IdeResetTools(IIdeBridge bridge)
{
    [McpServerTool]
    [SafeTool]
    [Description("Reset a Visual Studio instance whose UI thread has stopped answering (health ui_responsive false, or no answer at all). " +
                 "Without confirm it changes nothing and reports what a reset does: ask the user first, then call again with confirm true. " +
                 "A reset closes the instance without saving, so unsaved edits can be lost. Relaunch afterwards with ide_open_solution.")]
    public async Task<string> IdeResetInstance(
        [Description("Process id of the Visual Studio instance to reset")] int instancePid,
        [Description("Set true only after the user agreed in chat to close the instance without saving")] bool confirm = false,
        CancellationToken ct = default)
    {
        if (bridge.ListRunning().FirstOrDefault(i => i.Pid == instancePid) is null)
        {
            return Json(new { ok = false, error = Strings.Format("ResetNotFound", instancePid) });
        }

        var health = await bridge.CallRawAsync("health", new { }, null, ct, null, instancePid);
        if (IsResponsive(health))
        {
            return Json(new { ok = false, error = Strings.Format("ResetResponsive", instancePid) });
        }

        if (!confirm)
        {
            return Json(new { ok = false, needs_confirmation = true, instance_pid = instancePid, error = Strings.Format("ResetNeedsConfirmation", instancePid) });
        }

        using var process = Process.GetProcessById(instancePid);
        if (!string.Equals(process.ProcessName, "devenv", StringComparison.OrdinalIgnoreCase))
        {
            return Json(new { ok = false, error = Strings.Format("ResetNotDevenv", instancePid, process.ProcessName) });
        }

        ProcessStopper.Kill(process, "IDE instance reset");
        StartingInstances.Clear(instancePid);
        return Json(new { ok = true, reset = instancePid, next = Strings.Get("ResetNext") });
    }

    /// <summary>
    /// Brings a Visual Studio instance's window to the front so the user can look at it. A responsive instance is focused
    /// straight away. An unresponsive one is focused only after the user agreed in chat; without confirm it changes nothing.
    /// </summary>
    [McpServerTool]
    [SafeTool]
    [Description("Bring a Visual Studio instance's window to the front, for example so the user can investigate it. " +
                 "An unresponsive instance is focused only with confirm true, after the user agreed in chat: without confirm it changes nothing and asks. " +
                 "It only changes which window is shown; it does not stop, save or close anything.")]
    public async Task<string> IdeFocusInstance(
        [Description("Process id of the Visual Studio instance to bring to the front")] int instancePid,
        [Description("Set true only after the user agreed in chat to bring this unresponsive instance to the front")] bool confirm = false,
        CancellationToken ct = default)
    {
        if (bridge.ListRunning().FirstOrDefault(i => i.Pid == instancePid) is null)
        {
            return Json(new { ok = false, error = Strings.Format("ResetNotFound", instancePid) });
        }

        var health = await bridge.CallRawAsync("health", new { }, null, ct, null, instancePid);
        var responsive = IsResponsive(health);
        if (FocusDecision(responsive, confirm) == IdeFocusDecision.AskUser)
        {
            return Json(new { ok = false, needs_confirmation = true, instance_pid = instancePid, responsive, error = Strings.Format("FocusNeedsConfirmation", instancePid) });
        }

        var focused = IdeInstanceLifecycle.FocusWindow(instancePid);
        return focused
            ? Json(new { ok = true, focused = instancePid, responsive })
            : Json(new { ok = false, instance_pid = instancePid, responsive, error = Strings.Format("FocusFailed", instancePid) });
    }

    /// <summary>Focus without asking when the instance answers; an unresponsive one needs the user's confirm first.</summary>
    internal static IdeFocusDecision FocusDecision(bool responsive, bool confirm) => responsive || confirm ? IdeFocusDecision.Focus : IdeFocusDecision.AskUser;

    // Responsive means the health reply came back and its UI flag is not false. No reply at all is treated as not responsive.
    private static bool IsResponsive(string health)
    {
        using var doc = JsonDocument.Parse(health);
        if (!doc.RootElement.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
        {
            return false;
        }

        return !doc.RootElement.TryGetProperty("result", out var result)
            || !result.TryGetProperty("ui_responsive", out var flag)
            || flag.ValueKind != JsonValueKind.False;
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
