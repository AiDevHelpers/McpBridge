using System.Diagnostics;
using System.ServiceProcess;

namespace AiDevHelpers.Tray;

/// <summary>Start, stop, restart and startup type of the AiDevHelpers service, without UAC (the installing user holds the rights).</summary>
public interface IServiceControl
{
    void Start();

    void Stop();

    void Restart();

    void SetStartMode(bool automatic);
}

/// <summary>Runs an elevated script through the elevation path and returns its exit code and output.</summary>
public interface IElevatedRunner
{
    Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct);
}

public sealed record ElevatedResult(int ExitCode, string Message);

public sealed record ServiceActionResult(bool Ok, string Message);

/// <summary>
/// Runs one Services page action (unit 8.3). Each action is checked against ServiceActionRules first, so a stale button cannot run an
/// action the current state forbids. Install and uninstall run their script elevated; the others go to the service controller.
/// </summary>
public sealed class ServiceActions(IServiceControl control, IElevatedRunner runner, string installScript, string uninstallScript)
{
    public async Task<ServiceActionResult> RunAsync(ServiceAction action, ServiceState state, string sourceFolder, CancellationToken ct)
    {
        if (!ServiceActionRules.Allowed(state).Contains(action))
        {
            return new ServiceActionResult(false, $"{action} is not allowed while the service is {state}.");
        }

        switch (action)
        {
            case ServiceAction.Install:
                return await Elevated(installScript, ["-SourceFolder", sourceFolder], ct).ConfigureAwait(false);
            case ServiceAction.Uninstall:
                return await Elevated(uninstallScript, [], ct).ConfigureAwait(false);
            default:
                try
                {
                    switch (action)
                    {
                        case ServiceAction.Start: control.Start(); break;
                        case ServiceAction.Stop: control.Stop(); break;
                        case ServiceAction.Restart: control.Restart(); break;
                        case ServiceAction.StartupAutomatic: control.SetStartMode(true); break;
                        case ServiceAction.StartupManual: control.SetStartMode(false); break;
                    }

                    return new ServiceActionResult(true, $"{action} done.");
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.ServiceProcess.TimeoutException)
                {
                    return new ServiceActionResult(false, $"{action} failed: {ex.Message}");
                }
        }
    }

    private async Task<ServiceActionResult> Elevated(string script, string[] args, CancellationToken ct)
    {
        var result = await runner.RunAsync(script, args, ct).ConfigureAwait(false);
        return result.ExitCode == 0
            ? new ServiceActionResult(true, result.Message)
            : new ServiceActionResult(false, $"exit {result.ExitCode}: {result.Message}");
    }
}

/// <summary>
/// Stands in until install and uninstall are wired to the elevation path. The Services page does not offer those actions yet, so this
/// is never reached from the UI.
/// </summary>
public sealed class UnwiredElevatedRunner : IElevatedRunner
{
    public Task<ElevatedResult> RunAsync(string scriptPath, string[] args, CancellationToken ct) =>
        Task.FromResult(new ElevatedResult(1, "Install and uninstall are not wired to the elevation path yet."));
}

/// <summary>The real service controller. Start and stop use ServiceController; startup type uses sc.exe, which the granted rights allow.</summary>
public sealed class WindowsServiceControl(string serviceName = "AiDevHelpers") : IServiceControl
{
    public void Start() => Wait(() => { using var sc = new ServiceController(serviceName); sc.Start(); }, ServiceControllerStatus.Running);

    public void Stop() => Wait(() => { using var sc = new ServiceController(serviceName); sc.Stop(); }, ServiceControllerStatus.Stopped);

    public void Restart()
    {
        Stop();
        Start();
    }

    public void SetStartMode(bool automatic)
    {
        using var process = Process.Start(new ProcessStartInfo("sc.exe", $"config {serviceName} start= {(automatic ? "auto" : "demand")}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("sc.exe did not start.");
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"sc.exe config failed with {process.ExitCode}.");
        }
    }

    private void Wait(Action change, ServiceControllerStatus target)
    {
        change();
        using var sc = new ServiceController(serviceName);
        sc.WaitForStatus(target, TimeSpan.FromSeconds(30));
    }
}
