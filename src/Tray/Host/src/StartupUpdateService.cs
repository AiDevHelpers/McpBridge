using AiDevHelpers.Updates;

namespace AiDevHelpers.Host;

/// <summary>
/// Runs once when the Host starts, before the supervisor (hosted services start in registration order and each start is awaited). It locks
/// the updates folder (admins and SYSTEM write, users read) and installs the newest staged package, so an update staged before a restart
/// is applied before MCP.Http starts. A failure is logged and the Host still starts.
/// </summary>
/// <summary>Makes the service restart itself after a non-zero exit (failureflag 1). The Host runs as SYSTEM, so it can set this itself.</summary>
public static class ServiceRecovery
{
    /// <summary>True when sc.exe reports the flag is set.</summary>
    public static bool EnsureFailureFlag(string serviceName)
    {
        var info = new System.Diagnostics.ProcessStartInfo("sc.exe", $"failureflag {serviceName} 1")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(info) ?? throw new InvalidOperationException("sc.exe did not start.");
        _ = process.StandardOutput.ReadToEnd();
        _ = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0;
    }
}

public sealed class StartupUpdateService(
    IStagedUpdateInstaller installer,
    Func<string> runningVersion,
    string updatesRoot,
    Action<string> lockFolder,
    ILogger<StartupUpdateService> log,
    bool allowDevPackages = false,
    Func<bool>? ensureRecovery = null) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            lockFolder(updatesRoot);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Could not lock the updates folder; updates are not installed this start.");
            return Task.CompletedTask;
        }

        // The apply exits the Host with code 1 so the service manager restarts it. Without failureflag that exit does not restart
        // the service, so an update is not applied unless the restart is set up.
        if (ensureRecovery is not null && !ensureRecovery())
        {
            log.LogError("Recovery is not set to restart the service on a non-zero exit; not applying updates this start.");
            return Task.CompletedTask;
        }

        try
        {
            StagedInstallResult result = installer.InstallNewestAsync(runningVersion(), allowDevPackages, cancellationToken).GetAwaiter().GetResult();
            log.LogInformation("Startup update check: {Outcome} {Message}", result.Outcome, result.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Startup update install failed; the Host starts without it.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
