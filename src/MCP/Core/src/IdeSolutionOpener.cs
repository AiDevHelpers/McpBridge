using System.IO.Pipes;
using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.Common;
using AiDevHelpers.Common.Processes;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>How a solution gets a Visual Studio instance: through the broker when the repo allows it, otherwise through devenv.</summary>
internal interface ISolutionLauncher
{
    /// <summary>Starts devenv with the solution (normal path). Returns an error, or null when the launch started.</summary>
    string? LaunchDevenv(string solutionPath, out int? pid);

    /// <summary>The devenv.exe this solution should open in (its resolved edition), or null when it is not known.</summary>
    string? ExpectedDevenv(string solutionPath) => null;

    /// <summary>Launches through the broker when the repo's allow-all and elevation policy allow it. Used is false when it did not apply.</summary>
    Task<(bool Used, string? Error)> TryBrokerLaunchAsync(string solutionPath, CancellationToken ct);
}

/// <summary>The real launcher: devenv, or the broker's run channel for a repo whose allow-all is approved.</summary>
internal sealed class DevenvSolutionLauncher(IElevRunner? elevRunner) : ISolutionLauncher
{

    public string? LaunchDevenv(string solutionPath, out int? pid) => DevenvLauncher.Open(solutionPath, out pid);

    public string? ExpectedDevenv(string solutionPath) =>
        DevenvLauncher.Find(AiDevHelpers.Common.EditionResolver.ResolveForSolution(solutionPath, AiDevHelpers.Common.GlobalEdition.DefaultPath).Edition);

    public async Task<(bool Used, string? Error)> TryBrokerLaunchAsync(string solutionPath, CancellationToken ct)
    {
        if (elevRunner is null)
        {
            return (false, null);
        }

        var full = Path.GetFullPath(solutionPath);
        var repo = AiDevHelpers.Common.RepoSettingsFile.FindRepoRootFromFolder(Path.GetDirectoryName(full));
        if (repo is null || !AiDevHelpers.Common.ElevationPolicy.Decide(full).Elevated || !AllowAllApproved(repo))
        {
            return (false, null);
        }

        if (elevRunner is not IElevOpener opener)
        {
            return (false, null);
        }

        var edition = AiDevHelpers.Common.EditionResolver.ResolveForSolution(full, AiDevHelpers.Common.GlobalEdition.DefaultPath).Edition ?? "Normal";
        var result = await opener.OpenSolutionAsync(repo, full, edition, ct);
        return result.ExitCode == 0
            ? (true, null)
            : (true, Strings.Format("ElevatedOpenFailed", result.ExitCode, result.Output));
    }

    // True when this repo's settings file still has the hash the person approved allow-all for.
    private static bool AllowAllApproved(string repo)
    {
        var user = AiDevHelpers.Common.RepoSettingsFile.UserFilePath(repo);
        if (!File.Exists(user))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(user));
            if (!doc.RootElement.TryGetProperty("allowAll", out var entry))
            {
                return false;
            }

            var recorded = entry.GetProperty("settingsHash").GetString();
            var settings = AiDevHelpers.Common.RepoSettingsFile.SettingsPath(repo);
            return File.Exists(settings)
                && string.Equals(recorded, AiDevHelpers.Common.RepoSettingsFile.Hash(settings), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is JsonException or IOException or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }
}

/// <summary>
/// Opens a solution in Visual Studio and returns once its bridge answers. Reuses a running instance, waits with an injected delay so
/// the wait can be tested, and reports a timeout as "not ready" rather than failing.
/// </summary>
internal sealed class IdeSolutionOpener(
    ISolutionLauncher launcher,
    Func<string, VsInstance?> findInstance,
    Func<VsInstance, bool> bridgeAnswers,
    Func<TimeSpan, CancellationToken, Task> delay,
    Func<DateTime> now,
    TimeSpan readyTimeout,
    Func<int, string?>? exePathOf = null,
    Func<string, CancellationToken, Task<string?>>? closeAsync = null)
{
    private readonly Func<int, string?> _exePathOf = exePathOf ?? ProcessExePath;
    private readonly Func<string, CancellationToken, Task<string?>> _closeAsync = closeAsync ?? ((_, _) => Task.FromResult<string?>(null));

    // Solution path -> the chat that opened it. A lock lasts while that chat's instance is running.
    private readonly Dictionary<string, string> _locks = new(StringComparer.OrdinalIgnoreCase);

    // The running instance counts for reuse only when it is the devenv this solution should open in (or its path is unknown).
    private bool CanReuse(VsInstance instance, string? expectedDevenv) =>
        expectedDevenv is null || IdeInstanceLifecycle.IsReusable(_exePathOf(instance.Pid), expectedDevenv);

    private static string? ProcessExePath(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    public async Task<string> OpenAsync(string solutionPath, CancellationToken ct)
    {
        if (!File.Exists(solutionPath))
        {
            return Json(new { ok = false, error = Strings.Get("SolutionFileMissing") });
        }

        // Reuse an instance that already has this solution open, so a second devenv is not started for it.
        var expectedDevenv = launcher.ExpectedDevenv(solutionPath);
        var existing = findInstance(solutionPath);
        if (existing is not null && CanReuse(existing, expectedDevenv))
        {
            return Json(new { ok = true, opened = solutionPath, already_running = true, instance_pid = existing.Pid });
        }

        // With an approved allow-all for the repo and an elevation policy, the launch goes through the broker's run channel,
        // so no UAC prompt. Otherwise the normal launch (with its own UAC prompt when elevation is needed) is used.
        var brokered = await launcher.TryBrokerLaunchAsync(solutionPath, ct);
        if (brokered.Error is not null)
        {
            return Json(new { ok = false, error = brokered.Error });
        }

        int? launchedPid = null;
        if (!brokered.Used)
        {
            var error = launcher.LaunchDevenv(solutionPath, out var startedPid);
            if (error is null && startedPid is { } launched)
            {
                StartingInstances.Write(launched, solutionPath);
                launchedPid = launched;
            }

            if (error is not null)
            {
                return Json(new { ok = false, error });
            }
        }

        // Return only once the new instance has registered and its bridge answers, so a follow-up call does not race it.
        var deadline = now() + readyTimeout;
        while (now() < deadline)
        {
            var started = findInstance(solutionPath);
            if (started is not null && CanReuse(started, expectedDevenv) && bridgeAnswers(started))
            {
                StartingInstances.Clear(started.Pid);
                return Json(new { ok = true, opened = solutionPath, already_running = false, instance_pid = started.Pid, bridge_ready = true });
            }

            await delay(TimeSpan.FromMilliseconds(500), ct);
        }

        // A launch whose bridge never answered is not reported as starting: its marker is cleared.
        if (launchedPid is { } timedOut)
        {
            StartingInstances.Clear(timedOut);
        }

        return Json(new { ok = false, opened = solutionPath, bridge_ready = false, error = Strings.Get("OpenBridgeNotReady") });
    }

    /// <summary>
    /// Opens a solution for one chat. A solution held by another chat is refused, and nothing is closed or launched.
    /// A chat that already holds a different solution closes its own instance first; that refuses if documents are unsaved.
    /// </summary>
    public async Task<string> OpenForChatAsync(string solutionPath, string chatId, CancellationToken ct)
    {
        foreach (var locked in _locks.Keys.ToList())
        {
            if (findInstance(locked) is null)
            {
                _locks.Remove(locked);
            }
        }

        if (_locks.TryGetValue(solutionPath, out var holder) && !string.Equals(holder, chatId, StringComparison.Ordinal))
        {
            return Json(new { ok = false, held_by_other_chat = true, error = Strings.Get("SolutionHeldByOtherChat") });
        }

        var previous = _locks.FirstOrDefault(l => l.Value == chatId && !string.Equals(l.Key, solutionPath, StringComparison.OrdinalIgnoreCase));
        if (previous.Key is not null)
        {
            var closeError = await _closeAsync(previous.Key, ct);
            if (closeError is not null)
            {
                return Json(new { ok = false, error = closeError });
            }

            _locks.Remove(previous.Key);
        }

        var result = await OpenAsync(solutionPath, ct);
        if (JsonDocument.Parse(result).RootElement.GetProperty("ok").GetBoolean())
        {
            _locks[solutionPath] = chatId;
        }

        return result;
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);

    /// <summary>True when the instance's pipe accepts a connection, which is how the bridge says it is ready.</summary>
    public static bool PipeAnswers(VsInstance instance)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", instance.PipeName, PipeDirection.InOut);
            pipe.Connect(1000);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
