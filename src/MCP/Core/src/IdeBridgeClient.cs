using AiDevHelpers.Bridge;
using AiDevHelpers.Common;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>One reply from an IDE bridge: did it work, what did it return, which instance answered.</summary>
public sealed record BridgeReply(bool Ok, JsonElement? Result, string? Error, int? Pid, string? Ide)
{
    /// <summary>Builds a reply from the router's JSON. An empty or non-JSON reply is a failure, never an exception.</summary>
    public static BridgeReply FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new BridgeReply(false, null, Strings.Get("BridgeReplyEmpty"), null, null);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new BridgeReply(false, null, Strings.Get("BridgeReplyNotObject"), null, null);
            }

            bool ok = root.TryGetProperty("ok", out JsonElement okProp) && okProp.ValueKind == JsonValueKind.True;
            JsonElement? result = ok && root.TryGetProperty("result", out JsonElement r) && r.ValueKind != JsonValueKind.Null ? r.Clone() : null;
            string? error = root.TryGetProperty("error", out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            int? pid = root.TryGetProperty("instance_pid", out JsonElement p) && p.TryGetInt32(out int pidValue) ? pidValue : null;
            string? answeredBy = root.TryGetProperty("ide", out JsonElement i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
            return new BridgeReply(ok, result, error, pid, answeredBy);
        }
        catch (JsonException)
        {
            return new BridgeReply(false, null, Strings.Get("BridgeReplyNotJson"), null, null);
        }
    }
}

/// <summary>The one seam between the server (and the tray) and a running IDE (a Visual Studio or VS Code window).</summary>
public interface IIdeBridge
{
    /// <summary>
    /// Runs <paramref name="action" /> in a running IDE and returns the router's JSON unchanged (solution_path, busy, hint and
    /// instances included). <paramref name="ide" /> ("VisualStudio" or "VsCode") and <paramref name="instancePid" /> pick the target.
    /// </summary>
    Task<string> CallRawAsync(string action, object args, string? solutionPath, CancellationToken ct, string? ide = null, int? instancePid = null);

    /// <summary>The running IDE instances as the router's JSON.</summary>
    string ListInstancesJson();

    /// <summary>The running IDE instances.</summary>
    IReadOnlyList<VsInstance> ListRunning();

    /// <summary>The running instance that has <paramref name="solutionPath" /> open, or null.</summary>
    VsInstance? FindBySolution(string solutionPath);

    /// <summary>Runs <paramref name="action" /> in the IDE of the given kind ("VisualStudio" or "VsCode") and returns the typed reply.</summary>
    async Task<BridgeReply> CallAsync(string ide, string action, object args, CancellationToken ct) =>
        BridgeReply.FromJson(await CallRawAsync(action, args, null, ct, ide));
}

/// <summary>One call to the IDE router: the shape of <see cref="IdeInstanceRouter.CallAsync" />.</summary>
public delegate Task<string> IdeRouterCall(string action, object args, string? solutionPath, CancellationToken ct, string? ide, int? instancePid, ChatCaller? caller);

/// <summary>
/// Production bridge: <see cref="IdeInstanceRouter" /> over the IDE's named pipe. When no ide, instancePid or solutionPath is given and
/// both IDEs are running, the repo's preferred IDE (.claude/aidevhelpers.json) is the one called.
/// </summary>
public sealed class IdeInstanceBridge(Func<IReadOnlyList<VsInstance>>? running = null, Func<string?>? preferredIde = null, IdeRouterCall? router = null, Func<ChatCaller?>? caller = null, ILogger<IdeInstanceBridge>? logger = null) : IIdeBridge
{
    private readonly Func<IReadOnlyList<VsInstance>> _running = running ?? (() => VsInstanceRegistry.ListRunning());
    private readonly Func<string?> _preferredIde = preferredIde ?? RepoPreferredIde;
    private readonly Func<ChatCaller?> _caller = caller ?? (() => null);
    private readonly IdeRouterCall _router = router ?? ((action, args, solutionPath, ct, ide, pid, c) => IdeInstanceRouter.CallAsync(action, args, solutionPath, ct, ide, pid, c));
    private readonly ILogger? _logger = logger;

    public async Task<string> CallRawAsync(string action, object args, string? solutionPath, CancellationToken ct, string? ide = null, int? instancePid = null)
    {
        if (string.IsNullOrWhiteSpace(ide) && instancePid is null && string.IsNullOrWhiteSpace(solutionPath))
        {
            ide = IdePreference.Resolve(ide, instancePid, solutionPath, _running(), _preferredIde());
        }

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        string? reply = null;
        try
        {
            reply = await _router(action, args, solutionPath, ct, ide, instancePid, _caller());
            return reply;
        }
        finally
        {
            LogCall(action, ide, instancePid, solutionPath, System.Diagnostics.Stopwatch.GetElapsedTime(started), reply);
        }
    }

    /// <summary>One line per bridge call: action, target, outcome and time, so a slow or unanswering IDE shows in the host log.</summary>
    private void LogCall(string action, string? ide, int? pid, string? solutionPath, TimeSpan elapsed, string? reply)
    {
        var (ok, busy, error) = Outcome(reply);
        AiDevHelpers.Common.IdeDiagnosticLog.Record("bridge",
            $"{action} ide={ide} pid={pid} solution={solutionPath} {(ok ? "ok" : "failed busy=" + busy)} elapsedMs={elapsed.TotalMilliseconds:F0} error={error}");
        if (_logger is null)
        {
            return;
        }

        if (ok)
        {
            _logger.LogInformation("IDE bridge {Action} ide={Ide} pid={Pid} solution={Solution} ok elapsedMs={ElapsedMs:F0}", action, ide, pid, solutionPath, elapsed.TotalMilliseconds);
        }
        else
        {
            _logger.LogWarning(
                "IDE bridge {Action} ide={Ide} pid={Pid} solution={Solution} failed busy={Busy} elapsedMs={ElapsedMs:F0} error={Error}",
                action, ide, pid, solutionPath, busy, elapsed.TotalMilliseconds, error);
        }
    }

    /// <summary>Reads ok, busy and error from the router's reply. A missing or non-JSON reply counts as a failure, never an exception.</summary>
    private static (bool Ok, bool Busy, string? Error) Outcome(string? reply)
    {
        if (reply is null)
        {
            return (false, false, "the call ended without a reply");
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(reply);
            JsonElement root = doc.RootElement;
            bool ok = root.TryGetProperty("ok", out JsonElement okProp) && okProp.ValueKind == JsonValueKind.True;
            bool busy = root.TryGetProperty("busy", out JsonElement busyProp) && busyProp.ValueKind == JsonValueKind.True;
            string? error = root.TryGetProperty("error", out JsonElement errorProp) && errorProp.ValueKind == JsonValueKind.String ? errorProp.GetString() : null;
            return (ok, busy, error);
        }
        catch (JsonException)
        {
            return (false, false, "the reply was not JSON");
        }
    }

    public string ListInstancesJson() => IdeInstanceRouter.ListInstances();

    public IReadOnlyList<VsInstance> ListRunning() => _running();

    public VsInstance? FindBySolution(string solutionPath) => VsInstanceRegistry.FindBySolution(solutionPath);

    private static string? RepoPreferredIde()
    {
        string? root = RepoSettingsFile.FindRepoRootFromFolder(Directory.GetCurrentDirectory());
        return root is null ? null : PreferredIdeFile.Read(Path.Combine(root, ".claude", "aidevhelpers.json"));
    }
}

/// <summary>
/// Sends the global dialog settings (IdeTools) to each running IDE instance the first time the server sees it, and again when a value
/// changes. The bridge applies them with its configure action and reports a change as settingsChanged.
/// </summary>
internal sealed class BridgeSettingsService(IOptions<IdeToolsOptions> options, IIdeBridge bridge) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SendLimit = TimeSpan.FromSeconds(10);
    private readonly Dictionary<int, string> _sent = [];
    private readonly HashSet<int> _resumed = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var autoDismiss = options.Value.AutoDismissDialogs;
            var seconds = options.Value.ActionTimeoutSeconds;
            var current = $"{autoDismiss}|{seconds}";

            foreach (var instance in bridge.ListRunning())
            {
                if (_sent.TryGetValue(instance.Pid, out var last) && last == current)
                {
                    continue;
                }

                try
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    limit.CancelAfter(SendLimit);
                    if (!_resumed.Contains(instance.Pid))
                    {
                        // First contact with this instance in this server process: clear a quiesce an earlier server left behind.
                        await bridge.CallRawAsync(
                            "resume", new { }, solutionPath: null, limit.Token, instancePid: instance.Pid);
                        _resumed.Add(instance.Pid);
                    }

                    await bridge.CallRawAsync(
                        "configure",
                        new { autoDismissDialogs = autoDismiss, actionTimeoutSeconds = seconds },
                        solutionPath: null,
                        limit.Token,
                        instancePid: instance.Pid);
                    _sent[instance.Pid] = current;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Not sent: the next tick tries this instance again.
                }
            }
        }
    }
}

/// <summary>
/// The caller of one MCP session. The id is made once per instance (one MCP session), so two chats never share it.
/// Title, worktree and branch are read on each call, so a renamed chat or a switched branch shows up at once.
/// </summary>
public sealed class CallerIdentity(Func<string?> worktree, Func<string?> branch, Func<string?> title, Func<ChatRequestInfo?>? chat = null)
{
    private readonly string _id = Guid.NewGuid().ToString("N");

    /// <summary>The caller to send with the next call.</summary>
    public ChatCaller Current => chat?.Invoke() is { } request ? From(request) : new(_id, title(), worktree(), branch());

    private static ChatCaller From(ChatRequestInfo request)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var root = AiDevHelpers.Common.RepoSettingsFile.FindRepoRootFromFolder(request.Folder);
        return new ChatCaller(request.SessionId, ChatFacts.Title(request.Folder, request.SessionId, home), root ?? request.Folder, root is null ? null : ChatFacts.Branch(root));
    }
}
