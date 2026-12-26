using AiDevHelpers.Common;
using System.Diagnostics;
using System.ServiceProcess;

namespace AiDevHelpers.Tray;

/// <summary>Start, stop, restart and startup type of the AiDevHelpers service, without UAC (the installing user holds the rights).</summary>
public interface IServiceControl
{
    void Start();

    void Stop();

    void Restart();

    void SetStartMode(ServiceStartType type);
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
public sealed class ServiceActions(IServiceControl control, IElevatedRunner directUac, string installScript, string uninstallScript, string reinstallScript)
{
    public async Task<ServiceActionResult> RunAsync(ServiceAction action, ServiceState state, string sourceFolder, CancellationToken ct)
    {
        if (!ServiceActionRules.Allowed(state).Contains(action))
        {
            return new ServiceActionResult(false, Strings.Format("ActionNotAllowed", ActionLabel.Of(action), state));
        }

        switch (action)
        {
            case ServiceAction.Install:
                // Installs run through the direct UAC runner, not the scripthelper broker.
                return await Elevated(directUac, installScript, ["-SourceFolder", sourceFolder], ct).ConfigureAwait(false);
            case ServiceAction.Uninstall:
                // A real uninstall: the logon settings and the broker go with it. Reinstall does not pass this (it keeps them).
                return await Elevated(directUac, uninstallScript, ["-RemoveLogonSettings"], ct).ConfigureAwait(false);
            case ServiceAction.Reinstall:
                // One script does uninstall then install, so the tray can stop during the uninstall without leaving the service removed.
                // It runs through the direct UAC runner, not the scripthelper broker.
                var reinstalled = await directUac.RunAsync(reinstallScript, ["-SourceFolder", sourceFolder], ct).ConfigureAwait(false);
                return reinstalled.ExitCode == 0
                    ? new ServiceActionResult(true, reinstalled.Message)
                    : new ServiceActionResult(false, Strings.Format("ActionExit", reinstalled.ExitCode, reinstalled.Message));
            default:
                try
                {
                    switch (action)
                    {
                        case ServiceAction.Start: control.Start(); break;
                        case ServiceAction.Stop: control.Stop(); break;
                        case ServiceAction.Restart: control.Restart(); break;
                        case ServiceAction.StartupAutomatic: control.SetStartMode(ServiceStartType.Automatic); break;
                        case ServiceAction.StartupManual: control.SetStartMode(ServiceStartType.Manual); break;
                        case ServiceAction.StartupDisabled: control.SetStartMode(ServiceStartType.Disabled); break;
                    }

                    return new ServiceActionResult(true, Strings.Format("ActionDone", ActionLabel.Of(action)));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.ServiceProcess.TimeoutException)
                {
                    return new ServiceActionResult(false, Strings.Format("ActionFailed", ActionLabel.Of(action), ex.Message));
                }
        }
    }

    private static async Task<ServiceActionResult> Elevated(IElevatedRunner elevatedRunner, string script, string[] args, CancellationToken ct)
    {
        var result = await elevatedRunner.RunAsync(script, args, ct).ConfigureAwait(false);
        return result.ExitCode == 0
            ? new ServiceActionResult(true, result.Message)
            : new ServiceActionResult(false, Strings.Format("ActionExit", result.ExitCode, result.Message));
    }
}

/// <summary>The page's label for an action, from the same resource strings as the buttons.</summary>
internal static class ActionLabel
{
    public static string Of(ServiceAction action) => Strings.Get(action switch
    {
        ServiceAction.Install => "ServiceInstall",
        ServiceAction.Uninstall => "ServiceUninstall",
        ServiceAction.Reinstall => "ServiceReinstall",
        ServiceAction.Start => "ServiceStart",
        ServiceAction.Stop => "ServiceStop",
        ServiceAction.Restart => "ServiceRestart",
        ServiceAction.StartupAutomatic => "ServiceStartAutomatic",
        ServiceAction.StartupDisabled => "ServiceStartDisabled",
        _ => "ServiceStartManual",
    });
}

/// <summary>The real service controller. Start and stop use ServiceController; startup type uses sc.exe, which the granted rights allow.</summary>
public sealed class WindowsServiceControl(string serviceName = "AiDevHelpers") : IServiceControl
{
    public void Start() => Wait(() => { using var sc = new ServiceController(serviceName); sc.Start(); }, ServiceControllerStatus.Running);

    public void Stop() => Wait(() => { using var sc = new ServiceController(serviceName); ProcessStopper.Record($"stop service {serviceName}", "user stop request"); sc.Stop(); }, ServiceControllerStatus.Stopped);

    public void Restart()
    {
        Stop();
        Start();
    }

    public void SetStartMode(ServiceStartType type)
    {
        var value = type switch
        {
            ServiceStartType.Automatic => "auto",
            ServiceStartType.Disabled => "disabled",
            _ => "demand",
        };
        using var process = Process.Start(new ProcessStartInfo("sc.exe", $"config {serviceName} start= {value}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }) ?? throw new InvalidOperationException(Strings.Get("ScNotStarted"));
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(Strings.Format("ScConfigFailed", process.ExitCode));
        }
    }

    private void Wait(Action change, ServiceControllerStatus target)
    {
        change();
        using var sc = new ServiceController(serviceName);
        sc.WaitForStatus(target, TimeSpan.FromSeconds(30));
    }
}
