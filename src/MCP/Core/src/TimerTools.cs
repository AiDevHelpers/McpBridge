using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>The timer logic without the MCP context, so tests can call it directly. The tools pass the session's owner in.</summary>
internal static class TimerToolCore
{
    public static string Start(TimerRegistry registry, string owner, string id, int seconds, bool repeat, string message, int? idleTtlMinutes)
    {
        var result = registry.Start(owner, id, TimeSpan.FromSeconds(seconds), repeat, message, idleTtlMinutes);
        return result.Ok
            ? Json(new { ok = true, id = result.Id })
            : Json(new { ok = false, error = result.Error });
    }

    public static string Cancel(TimerRegistry registry, string owner, string id)
    {
        var result = registry.Cancel(owner, id);
        return result.Ok
            ? Json(new { ok = true, id })
            : Json(new { ok = false, error = result.Error });
    }

    public static string List(TimerRegistry registry, string owner)
    {
        var listing = registry.List(owner);
        return Json(new
        {
            ok = true,
            timers = listing.Timers.Select(t => new { id = t.Id, repeat = t.Repeat, nextDueUtc = t.NextDue, message = t.Message, idleTtlMinutes = t.IdleTtlMinutes }),
            events = listing.Events.Select(e => new { timerId = e.TimerId, message = e.Message, firedAtUtc = e.FiredAt }),
        });
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}

/// <summary>Timers that fire later and queue a message for this session (registry: TimerRegistry). Read the queue with timer_list.</summary>
[ToolCategory("timers")]
[McpServerToolType]
internal sealed class TimerTools
{
    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("Start a timer that fires once, or repeats every interval. Its message is queued for this session; read the queue with timer_list. Up to 20 timers per session and 200 in total. Delay 1 to 1800 seconds.")]
    public static string TimerStart(
        [Description("Timer id, unique within this session")] string id,
        [Description("Seconds until it fires (1 to 1800), or the repeat interval")] int seconds,
        [Description("Message queued when the timer fires")] string message,
        [Description("Repeat every interval instead of firing once")] bool repeat = false,
        [Description("Idle minutes before this session's timers are dropped (default 30, max 1440)")] int? idleTtlMinutes = null,
        RequestContext<CallToolRequestParams>? context = null)
    {
        var registry = RegistryOf(context);
        return registry is null
            ? Unavailable()
            : TimerToolCore.Start(registry, OwnerOf(context), id, seconds, repeat, message, idleTtlMinutes);
    }

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [SafeTool]
    [Description("Cancel one of this session's timers by id.")]
    public static string TimerCancel([Description("Timer id")] string id, RequestContext<CallToolRequestParams>? context = null)
    {
        var registry = RegistryOf(context);
        return registry is null ? Unavailable() : TimerToolCore.Cancel(registry, OwnerOf(context), id);
    }

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("List this session's waiting timers and the events they have fired. Reading clears the event queue.")]
    public static string TimerList(RequestContext<CallToolRequestParams>? context = null)
    {
        var registry = RegistryOf(context);
        return registry is null ? Unavailable() : TimerToolCore.List(registry, OwnerOf(context));
    }

    private static TimerRegistry? RegistryOf(RequestContext<CallToolRequestParams>? context) =>
        context?.Services?.GetService(typeof(TimerRegistry)) as TimerRegistry;

    private static string OwnerOf(RequestContext<CallToolRequestParams>? context) =>
        AiDevHelpers.MCP.Core.Services.TimerOwner.Of(context?.Server?.SessionId, context?.Services?.GetService(typeof(AiDevHelpers.MCP.Core.Services.ITimerOwners)) as AiDevHelpers.MCP.Core.Services.ITimerOwners);

    private static string Unavailable() => JsonSerializer.Serialize(new { ok = false, error = "timers_unavailable" });
}
