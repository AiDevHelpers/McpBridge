using System.Diagnostics;
using AiDevHelpers.Bridge;
using AiDevHelpers.Common;
using AiDevHelpers.Helpers.ProjectHelper;
using AiDevHelpers.MCP.Core.Services;
using VsInstance = AiDevHelpers.IdeHelpers.Core.VsInstance;

namespace AiDevHelpers.MCP.Core;

/// <summary>Starts an IDE that solution_new needs and that is not running.</summary>
internal interface ISolutionIdeStarter
{
    /// <summary>Starts Visual Studio with no solution, in the edition the solution path resolves to. Returns its pid, or an error.</summary>
    (int? Pid, string? Error) StartEmptyVisualStudio(string solutionPath);

    /// <summary>Opens the folder in a new VS Code window. Returns an error, or null when the launch started.</summary>
    string? OpenFolderInVsCode(string folder);
}

internal sealed class SolutionIdeStarter : ISolutionIdeStarter
{
    public (int? Pid, string? Error) StartEmptyVisualStudio(string solutionPath)
    {
        var devenv = DevenvLauncher.Find(EditionResolver.ResolveForSolution(solutionPath, GlobalEdition.DefaultPath).Edition);
        if (devenv is null)
        {
            return (null, Strings.Get("DevenvNotFound"));
        }

        var start = new ProcessStartInfo(devenv) { UseShellExecute = false };
        // Skips the Start window, which holds back the bridge package's autoload.
        start.ArgumentList.Add("/donotloadprojects");
        start.ArgumentList.Add(DevenvLauncher.ActivityLogSwitch);
        using var process = Process.Start(start);
        return process is null ? (null, Strings.Get("DevenvNotFound")) : (process.Id, null);
    }

    public string? OpenFolderInVsCode(string folder)
    {
        try
        {
            // code is a .cmd shim, so it goes through the shell.
            var start = new ProcessStartInfo("code") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            start.ArgumentList.Add(folder);
            using var process = Process.Start(start);
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return ex.Message;
        }
    }
}

/// <summary>
/// Visual Studio backend for when no empty instance was running at plan time. It runs only after the token checks, launches
/// (or reuses an instance that has appeared since), waits for that instance's bridge, then creates through it.
/// </summary>
internal sealed class LaunchingVsSolutionBackend(
    IIdeBridge bridge,
    ISolutionIdeStarter starter,
    Func<VsInstance, bool> bridgeAnswers,
    TimeSpan readyTimeout) : ISolutionBackend
{
    public string Name => "vs";

    public async Task<BackendResult> CreateAsync(SolutionCreate create, CancellationToken ct)
    {
        var pid = bridge.ListRunning().FirstOrDefault(IsEmptyVs)?.Pid;
        if (pid is null)
        {
            var path = Path.Combine(create.FolderFull, create.Name + "." + create.Format);
            var (started, error) = starter.StartEmptyVisualStudio(path);
            if (started is null)
            {
                return new BackendResult(false, error);
            }

            var waited = Stopwatch.StartNew();
            while (!bridge.ListRunning().Any(i => i.Pid == started && IsEmptyVs(i) && bridgeAnswers(i)))
            {
                if (waited.Elapsed > readyTimeout)
                {
                    return new BackendResult(false, Strings.Get("OpenBridgeNotReady"));
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            }

            pid = started;
        }

        return await new VsSolutionBackend(bridge, pid.Value).CreateAsync(create, ct);
    }

    private static bool IsEmptyVs(VsInstance instance) =>
        string.Equals(instance.Ide, "VisualStudio", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(instance.SolutionPath);
}

/// <summary>
/// VS Code backend for when no window was running: dotnet makes the solution, then VS Code starts on its folder. A launch
/// that fails leaves the solution in place, because it was created correctly.
/// </summary>
internal sealed class LaunchingVsCodeSolutionBackend(ISolutionIdeStarter starter, ISolutionBackend dotnet) : ISolutionBackend
{
    public string Name => "vscode";

    public async Task<BackendResult> CreateAsync(SolutionCreate create, CancellationToken ct)
    {
        var made = await dotnet.CreateAsync(create, ct);
        if (made.Success)
        {
            starter.OpenFolderInVsCode(create.FolderFull);
        }

        return made;
    }
}
