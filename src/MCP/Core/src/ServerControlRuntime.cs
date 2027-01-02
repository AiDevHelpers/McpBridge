using AiDevHelpers.Common;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>What a tool call gets while the server is not running. Pure, so it is tested without a server.</summary>
public static class ServerControlGate
{
    /// <summary>These tools work in every state, so the state can be read and set from a paused server.</summary>
    public static readonly string[] AlwaysAllowed = ["server_control_set", "server_control_status"];

    /// <summary>The refusal text for a tool call in this state, or null when the call may run.</summary>
    public static string? Refusal(string? toolName, ControlState state)
    {
        if (state.IsRunning || (toolName is not null && AlwaysAllowed.Contains(toolName, StringComparer.Ordinal)))
        {
            return null;
        }

        var suffix = string.IsNullOrWhiteSpace(state.Message) ? string.Empty : ": " + state.Message;
        return Strings.Format(state.State == ServerControl.Closing ? "ClosingRefusal" : "PausedRefusal", suffix);
    }
}

/// <summary>
/// The MCP sessions of this server process, each remembered from its last tool call, so a state change reaches every client that is
/// connected. Over HTTP one process serves several sessions; over stdio there is one.
/// </summary>
internal static class ControlSession
{
    private static readonly OwnerIndex<McpServer> Servers = new();

    /// <summary>Remembers a session's server. Called from every tool call.</summary>
    public static void Remember(McpServer server)
    {
        if (!string.IsNullOrEmpty(server.SessionId))
        {
            Servers.Remember(server.SessionId, server);
        }
    }

    /// <summary>The remembered server for one session, or null when the session is not known.</summary>
    public static McpServer? Find(string sessionId) =>
        string.IsNullOrEmpty(sessionId) ? null : Servers.Find(sessionId);

    /// <summary>The newest remembered server whose session maps to the owner, or null when none is connected.</summary>
    public static McpServer? FindForOwner(string owner, Func<string, string> ownerOf) => Servers.FindForOwner(owner, ownerOf);

    /// <summary>Runs <paramref name="send"/> for every remembered session. A session whose send fails is forgotten, since it is gone.</summary>
    public static async Task BroadcastAsync(Func<McpServer, Task> send)
    {
        foreach (var (id, server) in Servers.All())
        {
            try
            {
                await send(server).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or IOException or OperationCanceledException)
            {
                Servers.Forget(id);
            }
        }
    }
}

/// <summary>
/// Which MCP session planned each confirm token. Over HTTP one process serves several sessions, so a token planned in one chat must
/// not be confirmed from another. Tokens are learned from tool results that carry a "token" field.
/// </summary>
public static class PlanOwnership
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Owners = new(StringComparer.Ordinal);

    public static void Record(string token, string sessionId) => Owners[token] = sessionId;

    /// <summary>True unless the token was planned by a different session. An unknown token is left to the tool to refuse.</summary>
    public static bool MayUse(string token, string sessionId) =>
        !Owners.TryGetValue(token, out var owner) || string.Equals(owner, sessionId, StringComparison.Ordinal);

    /// <summary>Records the "token" field of a tool result's text, if it has one, as planned by this session.</summary>
    public static void RecordFrom(string resultText, string sessionId)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(resultText);
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && doc.RootElement.TryGetProperty("token", out var token)
                && token.ValueKind == System.Text.Json.JsonValueKind.String
                && !string.IsNullOrEmpty(token.GetString()))
            {
                Record(token.GetString()!, sessionId);
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Not JSON, so no token to learn.
        }
    }
}

/// <summary>A request, through the tray, for the person's yes on one call to a dangerous tool. The reply must echo the nonce and hash.</summary>
public sealed record ApprovalRequest(string Nonce, string ToolName, string ArgumentsHash, DateTime ExpiresUtc, string Action = "", string Target = "", string Reason = "", string Level = "", ApprovalSubject? Subject = null, string Plugin = "");

/// <summary>
/// The one thing a call acts on, in words the person can read. Any tool can give one: the prompt then shows it and offers only Allow
/// or Deny, so the yes is for this call and no stored choice covers it.
/// </summary>
public sealed record ApprovalSubject(string Title, string Description, string Source);

/// <summary>The tray's answer. Approved is true only when the person said yes for this call.</summary>
public sealed record ApprovalReply(string Nonce, string ArgumentsHash, bool Approved);

/// <summary>The channel to the person. A null reply, or no reply in time, means no approval.</summary>
public interface IApprovalChannel
{
    Task<ApprovalReply?> RequestAsync(ApprovalRequest request, CancellationToken ct);
}

/// <summary>
/// Asks for a dangerous call's approval and accepts only an exact yes: the nonce and the argument hash must match this request, and the
/// request must not have expired. Every other outcome is a refusal (fail closed). Pure except for the channel and the clock.
/// </summary>
public static class ApprovalGate
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// True when a call needs the person's yes on the tray. Only High and Critical tools ask; Low tools run without a prompt.
    /// The tray gate itself is unchanged for the tools that still ask.
    /// </summary>
    public static bool ShouldAsk(string toolName, string argumentsJson) =>
        ToolClassification.RequiresApproval(toolName);

    /// <param name="plannedCommand">For a confirm: the command its token will run, so the person sees what they approve. Replaces the action argument when given.</param>
    public static ApprovalRequest CreateRequest(string toolName, string argumentsJson, DateTime nowUtc, DangerLevel? level = null, string? plannedCommand = null, ApprovalSubject? subject = null) =>
        new(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), toolName, HashOf(toolName, argumentsJson), nowUtc + Limit,
            Action: string.IsNullOrWhiteSpace(plannedCommand) ? StringArgument(argumentsJson, "action") : plannedCommand.Trim(),
            Target: ApprovalScope.PathGated(toolName) ? ApprovalScope.TargetPathOf(argumentsJson) : StringArgument(argumentsJson, "containerName"),
            Reason: ReasonOf(argumentsJson) ?? string.Empty,
            Level: (level ?? ToolClassification.LevelOf(toolName)).ToString(),
            Subject: subject,
            Plugin: PluginOf(toolName));

    /// <summary>The id of the plugin that owns the tool, or empty for a built-in tool.</summary>
    private static string PluginOf(string toolName) =>
        ToolRegistry.Default.Find(toolName) is { IsPlugin: true } tool ? tool.Category : string.Empty;

    /// <summary>The text a client gets when the person did not approve a call: the tool, its danger level and the reason it gave.</summary>
    public static string RefusalText(string toolName, string argumentsJson) =>
        ReasonOf(argumentsJson) is null
            ? Strings.Format("ApprovalNeedsReason", toolName)
            : Strings.Format("ApprovalRefusedFor", toolName, ToolClassification.LevelOf(toolName).ToString(), ReasonOf(argumentsJson));

    /// <summary>The reason text for a tool that asks only sometimes: a policy of "request", or a path outside the person's folders.</summary>
    public const string OptionalReasonDescription = "Why this call is needed, in a sentence. Needed when the call asks the person for approval: they see it, and without it the call is refused.";

    /// <summary>The reason text for a tool that always asks. Every tool's schema carries one of the two (see ToolPolicyFilter.AddReasonSchema).</summary>
    public const string ReasonDescription = "Required: why this call is needed, in a sentence. The person sees it before approving; a call without it is refused.";

    /// <summary>A string argument, trimmed, or empty when it is missing, not a string, or the arguments are not an object.</summary>
    public static string StringArgument(string argumentsJson, string name)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argumentsJson);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object
                || !root.TryGetProperty(name, out var value)
                || value.ValueKind != System.Text.Json.JsonValueKind.String)
            {
                return string.Empty;
            }

            return value.GetString()?.Trim() ?? string.Empty;
        }
        catch (System.Text.Json.JsonException)
        {
            return string.Empty;
        }
    }

    public static string HashOf(string toolName, string argumentsJson) =>
        Sha256Hex.OfText(toolName + "\n" + argumentsJson);

    /// <summary>True only for a yes that echoes this request's nonce and argument hash, before it expires.</summary>
    public static bool Accepts(ApprovalRequest request, ApprovalReply? reply, DateTime nowUtc)
    {
        if (reply is null || !reply.Approved || nowUtc > request.ExpiresUtc)
        {
            return false;
        }

        return SameText(reply.Nonce, request.Nonce) && SameText(reply.ArgumentsHash, request.ArgumentsHash);
    }

    /// <summary>Asks the channel and returns whether the call may run. No channel, a timeout, an error or a refusal all mean no.</summary>
    /// <summary>The caller's 'reason' argument, trimmed. Null when it is missing, not a string, or blank, or the arguments are not an object.</summary>
    public static string? ReasonOf(string argumentsJson)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(argumentsJson);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object
                || !root.TryGetProperty("reason", out var reason)
                || reason.ValueKind != System.Text.Json.JsonValueKind.String)
            {
                return null;
            }

            var text = reason.GetString()?.Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// ApproveAsync with its wait written to call-timing.log: the tool, the outcome and how long the call waited on the tray.
    /// </summary>
    public static async Task<bool> ApproveTimedAsync(IApprovalChannel? channel, string toolName, string argumentsJson, Func<DateTime> now, CancellationToken ct, TimeSpan? wait = null, DangerLevel? level = null, string? plannedCommand = null, ApprovalSubject? subject = null)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var approved = await ApproveAsync(channel, toolName, argumentsJson, now, ct, wait, level, plannedCommand, subject);
        CallTimingLog.Record($"approval {toolName}", System.Diagnostics.Stopwatch.GetElapsedTime(started), $"outcome={(approved ? "approved" : "not-approved")}");
        return approved;
    }

    public static async Task<bool> ApproveAsync(IApprovalChannel? channel, string toolName, string argumentsJson, Func<DateTime> now, CancellationToken ct, TimeSpan? wait = null, DangerLevel? level = null, string? plannedCommand = null, ApprovalSubject? subject = null)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var reasonText = ReasonOf(argumentsJson) ?? string.Empty;
        // Refused calls are logged too, so a missing reason or channel shows up next to the prompts it blocked.

        // A call with no reason is refused before the person is asked, so no prompt shows an unexplained call.
        if (channel is null || reasonText.Length == 0)
        {
            AuditDecision(toolName, level, argumentsJson, plannedCommand, subject, reasonText,
                channel is null ? "refused-no-channel" : "refused-no-reason", started);
            return false;
        }

        var request = CreateRequest(toolName, argumentsJson, now(), level, plannedCommand, subject);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(wait ?? Limit);
        try
        {
            var reply = await channel.RequestAsync(request, limit.Token).ConfigureAwait(false);
            var approved = Accepts(request, reply, now());
            ApprovalAuditLog.Record(request.ToolName, request.Level, request.Action, request.Target, request.Plugin, reasonText,
                approved ? "approved" : reply is null ? "no-reply" : "denied", System.Diagnostics.Stopwatch.GetElapsedTime(started));
            return approved;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            ApprovalAuditLog.Record(request.ToolName, request.Level, request.Action, request.Target, request.Plugin, reasonText,
                limit.IsCancellationRequested ? "timed-out" : "error-" + ex.GetType().Name, System.Diagnostics.Stopwatch.GetElapsedTime(started));
            return false;
        }
    }

    private static void AuditDecision(string toolName, DangerLevel? level, string argumentsJson, string? plannedCommand, ApprovalSubject? subject,
        string reasonText, string outcome, long started)
    {
        var request = CreateRequest(toolName, argumentsJson, DateTime.UtcNow, level, plannedCommand, subject);
        ApprovalAuditLog.Record(toolName, request.Level, request.Action, request.Target, request.Plugin, reasonText, outcome,
            System.Diagnostics.Stopwatch.GetElapsedTime(started));
    }

    private static bool SameText(string a, string b)
    {
        var x = Encoding.UTF8.GetBytes(a);
        var y = Encoding.UTF8.GetBytes(b);
        return x.Length == y.Length && CryptographicOperations.FixedTimeEquals(x, y);
    }
}

/// <summary>Which MCP tools are dangerous, read from their [DangerousTool] attribute. A tool's name is its method name in snake_case.</summary>
public static class ToolClassification
{
    /// <summary>The tool's danger level; None for a safe tool or an unknown name (see <see cref="RequiresApproval"/> for the unknown case).</summary>
    public static DangerLevel LevelOf(string? toolName) => ToolRegistry.Default.Find(toolName)?.Level ?? DangerLevel.None;

    /// <summary>True for any dangerous tool (Low and up). The gate looks at these calls.</summary>
    public static bool IsDangerous(string? toolName) => LevelOf(toolName) != DangerLevel.None;

    /// <summary>
    /// True when the person must approve every call: High and Critical tools, whatever the paths say, and any name the registry does not know
    /// (fail closed: a tool with no descriptor is never treated as safe).
    /// </summary>
    public static bool RequiresApproval(string? toolName) =>
        toolName is not null && (ToolRegistry.Default.Find(toolName) is not { } descriptor || descriptor.Level >= DangerLevel.High);
}

/// <summary>
/// The wire format of an approval over the approval pipe: one JSON line each way. The MCP server writes a request; the tray writes a reply
/// that echoes the nonce and the argument hash. Both sides use this one class, so the contract is in one place.
/// </summary>
public static class ApprovalWire
{
    public const string PipeNamePrefix = "AiDevHelpers.Approval.";

    /// <summary>The pipe name for the signed-in user. Both the MCP server and the tray run as that user, so they agree on it without config.</summary>
    public static string PipeNameForCurrentUser() =>
        PipeNamePrefix + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;

    public static string Encode(ApprovalRequest request) =>
        System.Text.Json.JsonSerializer.Serialize(new { nonce = request.Nonce, tool = request.ToolName, argumentsHash = request.ArgumentsHash, expiresUtc = request.ExpiresUtc, action = request.Action, target = request.Target, reason = request.Reason, level = request.Level, subject = request.Subject, plugin = request.Plugin });

    public static string Encode(ApprovalReply reply) =>
        System.Text.Json.JsonSerializer.Serialize(new { nonce = reply.Nonce, argumentsHash = reply.ArgumentsHash, approved = reply.Approved });

    public static ApprovalRequest? DecodeRequest(string line)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(line);
            var root = doc.RootElement;
            return new ApprovalRequest(
                root.GetProperty("nonce").GetString() ?? string.Empty,
                root.GetProperty("tool").GetString() ?? string.Empty,
                root.GetProperty("argumentsHash").GetString() ?? string.Empty,
                root.GetProperty("expiresUtc").GetDateTime(),
                Action: OptionalString(root, "action"),
                Target: OptionalString(root, "target"),
                Reason: OptionalString(root, "reason"),
                Level: OptionalString(root, "level"),
                Subject: OptionalSubject(root),
                Plugin: OptionalString(root, "plugin"));
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static ApprovalSubject? OptionalSubject(System.Text.Json.JsonElement root) =>
        root.TryGetProperty("subject", out var value) && value.ValueKind == System.Text.Json.JsonValueKind.Object
            ? new ApprovalSubject(OptionalString(value, "Title"), OptionalString(value, "Description"), OptionalString(value, "Source"))
            : null;

    private static string OptionalString(System.Text.Json.JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    public static ApprovalReply? DecodeReply(string line)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(line);
            var root = doc.RootElement;
            return new ApprovalReply(
                root.GetProperty("nonce").GetString() ?? string.Empty,
                root.GetProperty("argumentsHash").GetString() ?? string.Empty,
                root.GetProperty("approved").GetBoolean());
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>The MCP side of the approval pipe: connects, sends the request, and reads the reply. No pipe, or no reply, is no answer.</summary>
public sealed class ApprovalPipeChannel(string pipeName) : IApprovalChannel
{
    public async Task<ApprovalReply?> RequestAsync(ApprovalRequest request, CancellationToken ct)
    {
        await using var pipe = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
        await pipe.ConnectAsync(ct).ConfigureAwait(false);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
        await writer.WriteLineAsync(ApprovalWire.Encode(request)).ConfigureAwait(false);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        return line is null ? null : ApprovalWire.DecodeReply(line);
    }
}

/// <summary>The tray side of the approval pipe: reads one request, asks the person through <paramref name="decide"/>, and replies with
/// the request's nonce and hash. A request it cannot read gets no reply.</summary>
public static class ApprovalPipeServer
{
    public static Task ServeOnceAsync(System.IO.Pipes.NamedPipeServerStream pipe, Func<ApprovalRequest, Task<bool>> decide, CancellationToken ct) =>
        ServeOnceAsync(pipe, decide, _ => Task.FromResult(new ClientConnectDecision(false)), ct);

    /// <summary>
    /// Serves one line. A client-connect line is answered by <paramref name="decideConnect"/>, echoing its nonce and digest. A tool line is
    /// answered by <paramref name="decide"/>. Any other line gets no reply, which the client reads as a refusal.
    /// </summary>
    public static async Task ServeOnceAsync(System.IO.Pipes.NamedPipeServerStream pipe, Func<ApprovalRequest, Task<bool>> decide,
        Func<ClientConnectRequest, Task<ClientConnectDecision>> decideConnect, CancellationToken ct)
    {
        await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        if (line is null)
        {
            return;
        }

        var connect = ClientConnectWire.DecodeRequest(line);
        if (connect is not null)
        {
            var decision = await decideConnect(connect).ConfigureAwait(false);
            await writer.WriteLineAsync(ClientConnectWire.Encode(new ClientConnectReply(connect.Nonce, connect.Digest, decision.Approved, decision.AlwaysAllow))).ConfigureAwait(false);
            return;
        }

        var request = ApprovalWire.DecodeRequest(line);
        if (request is null)
        {
            return;
        }

        var approved = await decide(request).ConfigureAwait(false);
        await writer.WriteLineAsync(ApprovalWire.Encode(new ApprovalReply(request.Nonce, request.ArgumentsHash, approved))).ConfigureAwait(false);
    }
}

/// <summary>
/// Watches the shared control state. On a change it tells this process's client (a log notification), and on a switch to
/// <c>closing</c> it stops the process after a short pause so the update can replace its files. A server that starts while
/// the state is already paused or closing refuses calls but keeps running.
/// </summary>
internal sealed class ServerControlService(IHostApplicationLifetime lifetime, IIdeBridge bridge) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ClosingGrace = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan QuiesceLimit = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var last = ServerControl.Read().State;
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var current = ServerControl.Read();
            if (current.State == last)
            {
                continue;
            }

            last = current.State;
            await NotifyAsync(current, stoppingToken);

            if (current.State == ServerControl.Closing)
            {
                // Each IDE instance finishes its running step and stops taking actions first. Retry until all confirm or the state
                // changes; stop only when every instance has confirmed.
                var stop = false;
                while (ServerControl.Read().State == ServerControl.Closing)
                {
                    if (await QuiesceInstancesAsync(bridge, stoppingToken))
                    {
                        stop = true;
                        break;
                    }

                    await Task.Delay(Interval, stoppingToken);
                }

                if (!stop)
                {
                    continue;
                }

                // Give the notification and any reply in flight a moment, then release the process.
                await Task.Delay(ClosingGrace, stoppingToken);
                ProcessStopper.Record("host application stop", "server control closing");
                lifetime.StopApplication();
                return;
            }
        }
    }

    /// <summary>
    /// Asks every running IDE instance to finish its step and stop taking actions (its <c>quiesce</c> action). True only when each one
    /// confirmed. An instance that cannot be reached counts as not confirmed, so the server keeps running and the closing state stays.
    /// </summary>
    internal static async Task<bool> QuiesceInstancesAsync(IIdeBridge bridge, CancellationToken ct)
    {
        var confirmed = true;
        foreach (var instance in bridge.ListRunning())
        {
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(QuiesceLimit);
                var json = await bridge.CallRawAsync("quiesce", new { }, solutionPath: null, limit.Token, instancePid: instance.Pid);
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var ok = doc.RootElement.TryGetProperty("ok", out var okProp) && okProp.ValueKind == System.Text.Json.JsonValueKind.True;
                confirmed &= ok;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                confirmed = false;
            }
        }

        return confirmed;
    }

    private static async Task NotifyAsync(ControlState state, CancellationToken ct)
    {
        var suffix = string.IsNullOrWhiteSpace(state.Message) ? string.Empty : ": " + state.Message;

        // The MCP logging feature is deprecated as of spec 2026-07-28 (SEP-2577) with no replacement yet. A client that ignores the
        // notice still sees the state from server_control_status and from the refused tool calls. Revisit when the SDK offers a replacement.
#pragma warning disable MCP9005
        var (level, text) = state.State switch
        {
            ServerControl.Paused => (LoggingLevel.Warning, Strings.Format("PausedNotice", suffix)),
            ServerControl.Closing => (LoggingLevel.Warning, Strings.Format("ClosingNotice", suffix)),
            _ => (LoggingLevel.Info, Strings.Get("ResumedNotice")),
        };

        try
        {
            await ControlSession.BroadcastAsync(server => server.SendNotificationAsync(
                NotificationMethods.LoggingMessageNotification,
                new LoggingMessageNotificationParams
                {
                    Level = level,
                    Logger = "AiDevHelpers.Control",
                    Data = System.Text.Json.JsonSerializer.SerializeToElement(new { state = state.State, message = text }),
                },
                cancellationToken: ct));
        }
#pragma warning restore MCP9005
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or IOException or OperationCanceledException)
        {
            // The client is gone; nothing to tell.
        }
    }
}
