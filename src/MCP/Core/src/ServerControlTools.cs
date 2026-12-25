using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Pause, close and resume every aidevtools server on this machine for an update. These tools work in every state.</summary>
[ToolCategory("server-control")]
[McpServerToolType]
internal sealed class ServerControlTools
{
    [McpServerTool(ReadOnly = false, Destructive = true)]
    [SafeTool]
    [Description("Set the control state for every aidevtools server on this machine. state: paused (tool calls are refused and each chat is told), " +
                 "closing (servers exit so an update can replace their files), or running (resume). The update order is paused, closing, update, running.")]
    public static string ServerControlSet(
        [Description("paused, closing or running")] string state,
        [Description("Optional: why, shown to each chat")] string? message = null)
    {
        try
        {
            var written = ServerControl.Write(state, message);
            return Json(new { ok = true, state = written.State, message = written.Message, updated_utc = written.UpdatedUtc });
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Read the control state shared by every aidevtools server on this machine.")]
    public static string ServerControlStatus()
    {
        var state = ServerControl.Read();
        var version = typeof(ServerControlTools).Assembly.GetName().Version?.ToString() ?? "unknown";
        var started = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
        return Json(new { ok = true, state = state.State, message = state.Message, updated_utc = state.UpdatedUtc, path = ServerControl.StatePath, version, pid = Environment.ProcessId, started_utc = started });
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
