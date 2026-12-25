using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Lists and kills the processes this MCP server started (test runs, dev commands, IDE launches).
/// Processes the server did not start cannot be killed through these tools.
/// </summary>
[ToolCategory("process-exec")]
[McpServerToolType]
internal sealed class ManagedProcessTools
{
    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("List the processes this MCP server started that are still running, with their label, age, and whether " +
                 "they respond. Use it to find hung test runs or launches.")]
    public static string ProcessList()
    {
        var processes = ManagedProcessRegistry.List();
        return JsonSerializer.Serialize(new { count = processes.Count, processes });
    }

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [DangerousTool(DangerLevel.Critical)]
    [Description("Kill a process this MCP server started, and its child processes. Refuses any pid the server did not start.")]
    public static string ProcessKill(
        [Description("Process id from ProcessList")] int pid, [Description("Required: why this call is needed, in a sentence. The person sees it before approving; a call without it is refused.")] string reason = "")
    {
        var (ok, message) = ManagedProcessRegistry.Kill(pid);
        return JsonSerializer.Serialize(new { ok, message });
    }
}

