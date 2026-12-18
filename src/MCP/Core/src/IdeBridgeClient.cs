using AiDevHelpers.Bridge;
using AiDevHelpers.Common;
using Microsoft.Extensions.Hosting;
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

/// <summary>Production bridge: <see cref="IdeInstanceRouter" /> over the IDE's named pipe.</summary>
public sealed class IdeInstanceBridge : IIdeBridge
{
    public Task<string> CallRawAsync(string action, object args, string? solutionPath, CancellationToken ct, string? ide = null, int? instancePid = null) =>
        IdeInstanceRouter.CallAsync(action, args, solutionPath, ct, ide, instancePid);

    public string ListInstancesJson() => IdeInstanceRouter.ListInstances();

    public IReadOnlyList<VsInstance> ListRunning() => VsInstanceRegistry.ListRunning();

    public VsInstance? FindBySolution(string solutionPath) => VsInstanceRegistry.FindBySolution(solutionPath);
}

/// <summary>
/// Sends the global dialog settings (IdeTools) to each running IDE instance the first time the server sees it, and again when a value
/// changes. The bridge applies them with its configure action and reports a change as settingsChanged.
/// </summary>
internal sealed class BridgeSettingsService(IOptions<IdeToolsOptions> options) : BackgroundService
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

            foreach (var instance in AiDevHelpers.IdeHelpers.Core.VsInstanceRegistry.ListRunning())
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
                        await AiDevHelpers.IdeHelpers.Core.IdeInstanceRouter.CallAsync(
                            "resume", new { }, solutionPath: null, limit.Token, instancePid: instance.Pid);
                        _resumed.Add(instance.Pid);
                    }

                    await AiDevHelpers.IdeHelpers.Core.IdeInstanceRouter.CallAsync(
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
