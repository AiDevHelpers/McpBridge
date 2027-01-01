using AiDevHelpers.Common;
using AiDevHelpers.Bridge;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>
/// Launches and stops Visual Studio instances on request. Launch reuses an instance that already has the solution
/// open. Kill first asks the instance to save every document, and refuses if any document stays unsaved.
/// </summary>
internal static class IdeInstanceLifecycle
{
    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(120);

    /// <summary>
    /// The devenv arguments that open <paramref name="solutionPath"/> in a new instance. /log writes the IDE's activity log (ActivityLog.xml
    /// under the user's VisualStudio settings folder), which vs_ui_delays reads.
    /// </summary>
    internal static IReadOnlyList<string> LaunchArguments(string solutionPath) => [solutionPath, DevenvLauncher.ActivityLogSwitch];

    public static async Task<string> LaunchAsync(IIdeBridge bridge, string solutionPath, CancellationToken ct, bool relaunchElevated = false, string? edition = null)
    {
        if (!File.Exists(solutionPath))
        {
            return Error(Strings.Format("SolutionFileNotFound", solutionPath));
        }

        var decision = AiDevHelpers.Common.ElevationPolicy.Decide(solutionPath);
        var devenv = IDELauncherService.FindVisualStudioPath(edition);
        var existing = Find(bridge, solutionPath);
        if (existing is not null && devenv is not null && !IsReusable(ExecutablePathOf(existing.Pid), devenv))
        {
            existing = null;
        }

        var state = existing is null ? AiDevHelpers.Common.Processes.ElevationState.Unknown : AiDevHelpers.Common.Processes.ProcessElevation.Of(existing.Pid);
        var action = ElevatedLaunch.Plan(decision, existing is not null, state, relaunchElevated);
        AiDevHelpers.Common.IdeDiagnosticLog.Record("launch",
            $"decision solution={solutionPath} existingPid={existing?.Pid} action={action} devenv={devenv}");

        switch (action)
        {
            case LaunchAction.Reuse:
                return Ok(new { already_running = true, instance_pid = existing!.Pid, solution_path = existing.SolutionPath, elevated = state == AiDevHelpers.Common.Processes.ElevationState.Elevated });
            case LaunchAction.AskRelaunch:
                return Ok(new
                {
                    already_running = true,
                    instance_pid = existing!.Pid,
                    solution_path = existing.SolutionPath,
                    elevated = false,
                    needs_elevated_relaunch = true,
                    reason = decision.Reason,
                    message = Strings.Format("IdeNeedsElevatedRelaunch", decision.Reason, existing.Pid),
                });
            case LaunchAction.RelaunchElevated:
                var closed = await KillAsync(bridge, solutionPath, ct);
                if (!closed.Contains("\"killed\":true", StringComparison.Ordinal))
                {
                    return closed;
                }

                break;
        }

        if (devenv is null)
        {
            return Error(Strings.Get("DevenvNotFoundByVswhere"));
        }

        var elevated = action is LaunchAction.StartElevated or LaunchAction.RelaunchElevated;
        var closedPid = action == LaunchAction.RelaunchElevated ? existing!.Pid : (int?)null;
        if (elevated)
        {
            try
            {
                ElevatedLaunch.StartElevated(devenv, LaunchArguments(solutionPath));
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                return Error(ElevatedLaunch.IsDeclined(ex) ? Strings.Get("IdeUacDeclined") : ex.Message);
            }
        }
        else
        {
            var startInfo = new ProcessStartInfo(devenv) { UseShellExecute = false };
            // No /edit: that switch opens the file in a running instance, so a second solution never gets its own.
            foreach (var argument in LaunchArguments(solutionPath))
            {
                startInfo.ArgumentList.Add(argument);
            }

            using (var process = Process.Start(startInfo))
            {
                // devenv can hand the solution to an already-running instance and exit, so the launched pid is not
                // the instance pid. The instance is found through its bridge manifest below.
                ManagedProcessRegistry.Track(process, "IDE launch");
            }
        }

        var launchedAt = DateTime.UtcNow;
        var deadline = launchedAt + LaunchTimeout;
        var responding = new List<bool>();
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var found = Find(bridge, solutionPath);

            // After a relaunch the closed instance's manifest can linger for a moment; only the new instance counts.
            // A registered manifest is not enough: the instance counts as launched only once its bridge answers a health call.
            if (found is not null && found.Pid != closedPid && await AnswersHealthAsync(bridge, solutionPath, found.Pid, ct))
            {
                if (!elevated)
                {
                    ManagedProcessRegistry.TrackPid(found.Pid, "IDE launch");
                }

                return Ok(new { already_running = false, instance_pid = found.Pid, solution_path = found.SolutionPath, elevated });
            }

            // A devenv started for this launch that stops responding before its bridge starts is hung. Report it and
            // leave it running: stopping it could lose unsaved work.
            var starting = StartingInstances(devenv, launchedAt);
            if (starting.Count > 0)
            {
                responding.Add(starting[0].Responding);
                if (IsStalled(responding, StallWindowSeconds))
                {
                    return Error(Strings.Format("BridgeHungAtStartup", starting[0].Id, StallWindowSeconds));
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }

        return Error(Strings.Format("BridgeNotRegistered", solutionPath, LaunchTimeout.TotalSeconds));
    }

    /// <summary>True when the instance's bridge answers a health call with ok. A reply that is not JSON, or an error, is not an answer.</summary>
    private static async Task<bool> AnswersHealthAsync(IIdeBridge bridge, string solutionPath, int pid, CancellationToken ct)
    {
        try
        {
            var raw = await bridge.CallRawAsync("health", new { }, solutionPath, ct, "VisualStudio", pid);
            using var doc = JsonDocument.Parse(raw);
            var answered = doc.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True;
            AiDevHelpers.Common.IdeDiagnosticLog.Record("health", $"pid={pid} solution={solutionPath} answered={answered}");
            return answered;
        }
        catch (JsonException)
        {
            AiDevHelpers.Common.IdeDiagnosticLog.Record("health", $"pid={pid} solution={solutionPath} answered=False (reply was not JSON)");
            return false;
        }
    }
    /// <summary>
    /// Brings the main window of a process to the front. A minimized window is restored first. Returns false when the
    /// process has no window or the system refuses the focus change.
    /// </summary>
    internal static bool FocusWindow(int pid)
    {
        IntPtr handle;
        try
        {
            using var process = Process.GetProcessById(pid);
            handle = process.MainWindowHandle;
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (handle == IntPtr.Zero)
        {
            return false;
        }

        // Windows only lets the foreground process move focus. A synthetic Alt tap makes this process count as the one that
        // last took input, which is the usual way to get SetForegroundWindow to succeed from a background process.
        NativeWindow.KeyboardEvent(0x12, 0, 0, UIntPtr.Zero);
        NativeWindow.KeyboardEvent(0x12, 0, 0x2, UIntPtr.Zero);
        _ = NativeWindow.ShowWindowAsync(handle, 9);
        return NativeWindow.SetForegroundWindow(handle);
    }

    private static class NativeWindow
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        internal static extern bool SetForegroundWindow(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        internal static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "keybd_event")]
        internal static extern void KeyboardEvent(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    }

    /// <summary>
    /// Saves all documents in the target instance, then kills it. Refuses, and kills nothing, if any document is
    /// still unsaved. The process must be devenv, so the kill can't reach an unrelated process.
    /// </summary>
    public static async Task<string> KillAsync(IIdeBridge bridge, string? solutionPath, CancellationToken ct, int? instancePid = null)
    {
        var reply = await bridge.CallRawAsync("prepareKill", new { }, solutionPath, ct, null, instancePid);
        using var doc = JsonDocument.Parse(reply);
        var root = doc.RootElement;

        if (!root.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
        {
            return reply;
        }

        var result = root.GetProperty("result");
        if (!result.GetProperty("safe").GetBoolean())
        {
            return Error(Strings.Get("NotKilledUnsaved"), result.GetProperty("unsaved").Clone());
        }

        var pid = root.GetProperty("instance_pid").GetInt32();
        using (var process = Process.GetProcessById(pid))
        {
            if (!string.Equals(process.ProcessName, "devenv", StringComparison.OrdinalIgnoreCase))
            {
                return Error(Strings.Format("NotKilledWrongProcess", pid, process.ProcessName));
            }

            try
            {
                ProcessStopper.Kill(process, "IDE instance stop");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // An elevated instance cannot be ended by a non-elevated server.
                return Error(Strings.Get("IdeKillElevatedDenied"));
            }
        }

        return Ok(new { killed = true, instance_pid = pid });
    }

    private static VsInstance? Find(IIdeBridge bridge, string solutionPath) =>
        bridge.ListRunning().FirstOrDefault(i =>
            !string.IsNullOrEmpty(i.SolutionPath) &&
            string.Equals(Path.GetFullPath(i.SolutionPath), Path.GetFullPath(solutionPath), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True when a running instance may be reused for a launch that needs <paramref name="devenv"/>: the same install,
    /// or an unknown install path (an elevated process cannot be read), which keeps the old reuse behaviour.
    /// </summary>
    public static bool IsReusable(string? runningExe, string devenv) =>
        runningExe is null || string.Equals(Path.GetFullPath(runningExe), Path.GetFullPath(devenv), StringComparison.OrdinalIgnoreCase);

    private const int StallWindowSeconds = 20;

    /// <summary>True when the last <paramref name="window"/> samples (one per second, oldest first) are all "not responding".</summary>
    public static bool IsStalled(IReadOnlyList<bool> responding, int window) =>
        responding.Count >= window && responding.Skip(responding.Count - window).All(r => !r);

    /// <summary>devenv processes of this install that started for the launch, with whether each is responding.</summary>
    private static List<(int Id, bool Responding)> StartingInstances(string devenv, DateTime launchedAt)
    {
        var result = new List<(int Id, bool Responding)>();
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("devenv"))
        {
            using (process)
            {
                try
                {
                    if (process.StartTime.ToUniversalTime() < launchedAt.AddSeconds(-2))
                    {
                        continue;
                    }

                    var path = ExecutablePathOf(process.Id);
                    if (path is not null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(devenv), StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add((process.Id, process.Responding));
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // The process exited while it was being read; it is not a starting instance any more.
                }
            }
        }

        return result;
    }

    private static string? ExecutablePathOf(int pid)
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

    private static string Ok(object payload) => JsonSerializer.Serialize(new { ok = true, ide = "VisualStudio", result = payload });

    private static string Error(string message, object? unsaved = null) =>
        JsonSerializer.Serialize(new { ok = false, ide = "VisualStudio", error = message, unsaved });
}
