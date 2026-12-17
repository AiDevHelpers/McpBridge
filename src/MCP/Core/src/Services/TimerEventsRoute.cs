using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>Timings for events/stream: the heartbeat, the longest stream before the server ends it, and how often a stream checks for new events.</summary>
public sealed record TimerEventsOptions(TimeSpan Heartbeat, TimeSpan MaxStream, TimeSpan PollInterval)
{
    public static TimerEventsOptions Default { get; } = new(TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(1));
}

/// <summary>
/// The SEP-3415 events methods for timer events (name "timers.fired"): events/list, events/poll and events/stream. Only clients that
/// declared the extension in their request _meta are routed here; the rest get -32601 from the SDK. Other events/* methods are not
/// handled, so they also get -32601.
/// </summary>
public static class TimerEventsRoute
{
    public const string ExtensionId = "io.modelcontextprotocol/events";
    public const string EventName = "timers.fired";

    private const string ClientCapsKey = "io.modelcontextprotocol/clientCapabilities";
    private const string SubscriptionKey = "io.modelcontextprotocol/subscriptionId";
    private const int InvalidParamsCode = -32602;
    private const int NotFoundCode = -32023;
    private const int DefaultMaxEvents = 50;
    private const int PollNextMs = 1000;

    public static bool ClientDeclares(JsonRpcRequest request) =>
        request.Params?["_meta"]?[ClientCapsKey]?["extensions"]?[ExtensionId] is not null;

    /// <summary>Handles the request and sends its replies. Returns false when this route does not handle the method.</summary>
    public static async Task<bool> TryHandleAsync(
        JsonRpcRequest request,
        string owner,
        Func<JsonRpcMessage, Task> send,
        TimerRegistry registry,
        TimerEventsOptions options,
        CancellationToken ct)
    {
        switch (request.Method)
        {
            case "events/list":
                await send(Reply(request, ListResult())).ConfigureAwait(false);
                return true;
            case "events/poll":
                await send(Poll(request, owner, registry)).ConfigureAwait(false);
                return true;
            case "events/stream":
                await StreamAsync(request, owner, send, registry, options, ct).ConfigureAwait(false);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Adds the extension to the server's capabilities and the routing filter to its incoming messages.</summary>
    public static void Install(McpServerOptions options, TimerRegistry registry, TimerEventsOptions timings)
    {
        options.Capabilities ??= new ServerCapabilities();
        options.Capabilities.Extensions ??= new Dictionary<string, object>();
        options.Capabilities.Extensions[ExtensionId] = JsonSerializer.SerializeToElement(new { });

        options.Filters.Message.IncomingFilters.Add(next => async (context, ct) =>
        {
            if (context.JsonRpcMessage is JsonRpcRequest request
                && request.Method.StartsWith("events/", StringComparison.Ordinal)
                && ClientDeclares(request)
                && await TryHandleAsync(
                    request,
                    TimerOwner.Of(context.Server.SessionId, context.Services?.GetService(typeof(ITimerOwners)) as ITimerOwners),
                    message => context.Server.SendMessageAsync(message, ct),
                    registry,
                    timings,
                    ct).ConfigureAwait(false))
            {
                return;
            }

            await next(context, ct).ConfigureAwait(false);
        });
    }

    /// <summary>The DI registration: the events route is installed on the MCP server options.</summary>
    public static IConfigureOptions<McpServerOptions> Configure(IServiceProvider services) =>
        new ConfigureOptions<McpServerOptions>(o => Install(o, services.GetRequiredService<TimerRegistry>(), TimerEventsOptions.Default));

    private static JsonNode ListResult() => JsonSerializer.SerializeToNode(new
    {
        resultType = "complete",
        events = new[]
        {
            new
            {
                name = EventName,
                description = "A timer you started with timer_start fired.",
                delivery = new[] { "poll", "push" },
                inputSchema = new { type = "object" },
                payloadSchema = new { type = "object" },
            },
        },
    })!;

    private static JsonRpcMessage Poll(JsonRpcRequest request, string owner, TimerRegistry registry)
    {
        var p = request.Params;
        if (StringParam(p, "name") != EventName)
        {
            return Error(request, NotFoundCode, "Unknown event.", new { kind = "event" });
        }

        if (!TryCursor(p, out var cursor))
        {
            return Error(request, InvalidParamsCode, "The cursor must be a number from an earlier poll, or null.", null);
        }

        var head = registry.Head(owner);
        if (cursor > head)
        {
            return Error(request, InvalidParamsCode, "The cursor is ahead of the event log.", null);
        }

        var max = Math.Clamp(IntParam(p, "maxEvents") ?? DefaultMaxEvents, 1, DefaultMaxEvents);
        var result = registry.Poll(owner, cursor, max);
        return Reply(request, new
        {
            resultType = "complete",
            events = result.Events.Select(Occurrence),
            cursor = result.Cursor.ToString(CultureInfo.InvariantCulture),
            truncated = result.Truncated,
            hasMore = result.HasMore,
            nextPollMs = PollNextMs,
        });
    }

    private static async Task StreamAsync(
        JsonRpcRequest request,
        string owner,
        Func<JsonRpcMessage, Task> send,
        TimerRegistry registry,
        TimerEventsOptions options,
        CancellationToken ct)
    {
        var p = request.Params;
        if (StringParam(p, "name") != EventName)
        {
            await send(Error(request, NotFoundCode, "Unknown event.", new { kind = "event" })).ConfigureAwait(false);
            return;
        }

        if (!TryCursor(p, out var cursor))
        {
            await send(Error(request, InvalidParamsCode, "The cursor must be a number from an earlier poll, or null.", null)).ConfigureAwait(false);
            return;
        }

        var heartbeat = StreamHeartbeat(p, options.Heartbeat);
        var maxAge = StreamMaxAge(p, options.MaxStream);
        var subscription = JsonSerializer.SerializeToNode(request.Id);
        var position = cursor ?? registry.Head(owner);
        var lastSent = DateTimeOffset.UtcNow;
        var started = DateTimeOffset.UtcNow;

        try
        {
            await send(Notice(request, "notifications/events/active", new { cursor = Text(position), truncated = false, heartbeatMs = (long)heartbeat.TotalMilliseconds })).ConfigureAwait(false);
            while (DateTimeOffset.UtcNow - started < maxAge)
            {
                ct.ThrowIfCancellationRequested();
                var result = registry.Poll(owner, position, DefaultMaxEvents);
                foreach (var evt in result.Events)
                {
                    await send(Notice(request, "notifications/events/event", Occurrence(evt))).ConfigureAwait(false);
                    position = evt.Seq;
                    lastSent = DateTimeOffset.UtcNow;
                }

                if (result.Truncated)
                {
                    position = result.Cursor;
                    await send(Notice(request, "notifications/events/active", new { cursor = Text(position), truncated = true, heartbeatMs = (long)heartbeat.TotalMilliseconds })).ConfigureAwait(false);
                }

                if (DateTimeOffset.UtcNow - lastSent >= heartbeat)
                {
                    await send(Notice(request, "notifications/events/heartbeat", new { cursor = Text(position) })).ConfigureAwait(false);
                    lastSent = DateTimeOffset.UtcNow;
                }

                await Task.Delay(options.PollInterval, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The client ended the stream. Nothing more is sent.
            return;
        }

        // The server ends a stream it has run for MaxStream. The final frame is the empty result with the subscription id.
        await send(new JsonRpcResponse
        {
            Id = request.Id,
            Result = JsonSerializer.SerializeToNode(new Dictionary<string, object?> { ["resultType"] = "complete", ["_meta"] = new Dictionary<string, object?> { [SubscriptionKey] = subscription } }),
        }).ConfigureAwait(false);
    }

    /// <summary>The client's heartbeatMs when it sent one (never below 10 ms); otherwise the server's heartbeat.</summary>
    private static TimeSpan StreamHeartbeat(JsonNode? parameters, TimeSpan fallback) =>
        IntParam(parameters, "heartbeatMs") is int ms ? TimeSpan.FromMilliseconds(Math.Max(10, ms)) : fallback;

    /// <summary>The client's maxAgeMs when it sent one, capped at the server's limit (never below 1 ms); otherwise the limit.</summary>
    private static TimeSpan StreamMaxAge(JsonNode? parameters, TimeSpan limit) =>
        IntParam(parameters, "maxAgeMs") is int ms
            ? TimeSpan.FromMilliseconds(Math.Clamp(ms, 1, (int)Math.Min(int.MaxValue, limit.TotalMilliseconds)))
            : limit;

    private static object Occurrence(TimerEvent evt) => new
    {
        eventId = Text(evt.Seq),
        name = EventName,
        timestamp = evt.FiredAt.ToString("O", CultureInfo.InvariantCulture),
        data = new { timerId = evt.TimerId, message = evt.Message },
        cursor = Text(evt.Seq),
    };

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static JsonRpcMessage Reply(JsonRpcRequest request, object result) => new JsonRpcResponse
    {
        Id = request.Id,
        Result = JsonSerializer.SerializeToNode(result),
    };

    private static JsonRpcMessage Notice(JsonRpcRequest request, string method, object payload)
    {
        var node = JsonSerializer.SerializeToNode(payload)!.AsObject();
        node["_meta"] = new JsonObject { [SubscriptionKey] = JsonSerializer.SerializeToNode(request.Id) };
        return new JsonRpcNotification { Method = method, Params = node };
    }

    private static JsonRpcMessage Error(JsonRpcRequest request, int code, string message, object? data) => new JsonRpcError
    {
        Id = request.Id,
        Error = new JsonRpcErrorDetail
        {
            Code = code,
            Message = message,
            Data = data is null ? null : JsonSerializer.SerializeToNode(data),
        },
    };

    private static string? StringParam(JsonNode? parameters, string key) =>
        parameters?[key] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static int? IntParam(JsonNode? parameters, string key) =>
        parameters?[key] is JsonValue value && value.TryGetValue(out int number) ? number : null;

    /// <summary>A missing or null cursor is "start from now" (null). A string cursor must be a non-negative whole number.</summary>
    private static bool TryCursor(JsonNode? parameters, out long? cursor)
    {
        cursor = null;
        var node = parameters?["cursor"];
        if (node is null || node is JsonValue { } v && v.GetValueKind() == JsonValueKind.Null)
        {
            return true;
        }

        if (node is JsonValue value && value.TryGetValue(out string? text) && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 0)
        {
            cursor = number;
            return true;
        }

        return false;
    }
}
