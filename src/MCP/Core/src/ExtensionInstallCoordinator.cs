using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.Helpers.ExtensionsHelper;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Runs a planned extension add. A Visual Studio add goes to one running instance; with none, the root's solution is opened,
/// or Visual Studio is started with no solution.
/// </summary>
internal sealed class ExtensionInstallCoordinator(
    ExtensionsService service,
    IIdeBridge bridge,
    Func<string, CancellationToken, Task<string>> openSolution,
    Func<CancellationToken, Task<string?>> startEmpty,
    Func<TimeSpan, CancellationToken, Task> delay)
{
    private const string VisualStudio = "VisualStudio";

    // Two half-seconds short of the minute an empty Visual Studio gets to register its bridge.
    private const int StartPolls = 119;

    public async Task<string> ConfirmAsync(string token, string? root, int? instancePid, CancellationToken ct)
    {
        IExtensionIde? ide = null;
        if (service.IdeOf(token) == ExtensionIde.VisualStudio)
        {
            var (pid, error) = await InstanceAsync(root, instancePid, ct);
            if (error is not null)
            {
                return Json(new { ok = false, error });
            }

            ide = new BridgeExtensionIde(bridge, pid);
        }

        var result = await service.ConfirmAddAsync(token, ide, ct);
        return Json(new { ok = result.Ok, exitCode = result.ExitCode, output = result.Output, pending = result.Pending, restartRequired = result.RestartRequired });
    }

    // Returns the instance to install into, or why there is none. The token is not spent here.
    private async Task<(int Pid, string? Error)> InstanceAsync(string? root, int? instancePid, CancellationToken ct)
    {
        var running = Running();
        if (instancePid is { } wanted)
        {
            return running.Any(i => i.Pid == wanted) ? (wanted, null) : (0, Strings.Format("ExtensionNoInstance", wanted));
        }

        if (running.Count == 0)
        {
            var failure = string.IsNullOrWhiteSpace(root) ? await startEmpty(ct) : await OpenAsync(root, ct);
            if (failure is not null)
            {
                return (0, failure);
            }

            for (var poll = 0; poll < StartPolls && (running = Running()).Count == 0; poll++)
            {
                await delay(TimeSpan.FromMilliseconds(500), ct);
            }
        }

        return running.Count switch
        {
            1 => (running[0].Pid, null),
            0 => (0, Strings.Get("OpenBridgeNotReady")),
            _ => (0, Strings.Format("ExtensionSeveralInstances", string.Join(", ", running.Select(i => i.Pid)))),
        };
    }

    private async Task<string?> OpenAsync(string root, CancellationToken ct)
    {
        var solution = Directory.Exists(root)
            ? Directory.EnumerateFiles(root, "*.slnx").Concat(Directory.EnumerateFiles(root, "*.sln")).FirstOrDefault()
            : null;
        if (solution is null)
        {
            return Strings.Format("NoSolutionIn", root);
        }

        var reply = JsonDocument.Parse(await openSolution(solution, ct)).RootElement;
        return reply.GetProperty("ok").GetBoolean() ? null
            : reply.TryGetProperty("error", out var why) ? why.GetString() : Strings.Get("OpenBridgeNotReady");
    }

    private List<VsInstance> Running() =>
        bridge.ListRunning().Where(i => string.Equals(i.Ide, VisualStudio, StringComparison.OrdinalIgnoreCase)).ToList();

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private sealed class BridgeExtensionIde(IIdeBridge bridge, int pid) : IExtensionIde
    {
        public async Task<ExtensionInstallReply> InstallAsync(string vsixPath, CancellationToken ct)
        {
            var reply = BridgeReply.FromJson(await bridge.CallRawAsync("extensionInstall", new { vsixPath }, null, ct, VisualStudio, pid));
            if (reply.Result is not { } result)
            {
                return new ExtensionInstallReply(false, false, false, reply.Error);
            }

            return new ExtensionInstallReply(
                result.GetProperty("ok").GetBoolean(),
                result.GetProperty("pending").GetBoolean(),
                result.GetProperty("restartRequired").GetBoolean(),
                result.TryGetProperty("error", out var why) ? why.GetString() : null);
        }
    }
}
