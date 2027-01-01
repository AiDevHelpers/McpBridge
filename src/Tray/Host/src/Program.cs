// The Host service (LocalSystem). It starts AiDevHelpers.MCP.Http in the user's session and restarts it with a bounded backoff
// (unit 2 of docs/plans/2026-11-26-tray-service.md). It installs signed updates (unit 10b) only from the admin-only updates folder,
// and only after the package's signature and hashes verify against the release key.
using AiDevHelpers.Common;
using System.Diagnostics;
using AiDevHelpers.Helpers.LogSink;
using AiDevHelpers.Helpers.WindowsSession;
using AiDevHelpers.Host;
using AiDevHelpers.Updates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// "plugins ..." is a command, not the service: it runs and exits.
if (args is ["plugins", .. var pluginArgs])
{
    return PluginsCli.Run(pluginArgs, PluginsCliContext.Installed());
}

var builder = Host.CreateApplicationBuilder(args);
// The Host's own log: %ProgramData%\AiDevHelpers\logs\host-*.log, bounded retention (unit 9).
builder.Logging.AddLogFileSink(LogFolders.Default, "host");
// Warnings and errors also go to the Windows Application log under the AiDevHelpers source (the Host runs as SYSTEM, so it can create the source).
builder.Logging.AddEventLog(settings =>
{
    settings.SourceName = "AiDevHelpers";
    settings.Filter = (_, level) => level >= LogLevel.Warning;
});
builder.Services.AddWindowsService(options => options.ServiceName = "AiDevHelpers");
builder.Services.AddSingleton<ISessionLauncher, WindowsSessionLauncher>();
builder.Services.AddSingleton<McpHold>();
// The update holds MCP.Http and the tray (unit 9); the watchdog stands down while the tray is held.
builder.Services.AddSingleton<TrayHold>();
builder.Services.AddSingleton(sp => new TrayUpdateControl(
    () => SessionFilter.ListSessions(), sp.GetRequiredService<ITrayProbe>(), (ITrayKiller)sp.GetRequiredService<ITrayProbe>(), sp.GetRequiredService<TrayHold>()));
builder.Services.AddSingleton<IMcpProcessControl>(sp => new UpdateHold(
    new McpProcessControl(sp.GetRequiredService<McpHold>()), sp.GetRequiredService<TrayUpdateControl>()));

// Updates (unit 10b). The install folder holds program files only; the updates folder is in ProgramData and admin-writable (UpdatesFolderAcl).
// Packages are accepted only with a valid signature from the release key (ReleaseSigningKeys).
string updatesRoot = Path.Combine(Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData", "AiDevHelpers", "updates");
string installDir = AppContext.BaseDirectory;
var http = new HttpClient();
// Debug builds only: a dev key from machine-only config (updates\keys\dev-public.key) admits dev packages. Release builds never do.
#if DEBUG
PackageSigningKey? devKey = DevSigningKey.Load(Path.Combine(updatesRoot, "keys", "dev-public.key"));
#else
PackageSigningKey? devKey = null;
#endif
bool allowDev = devKey is not null;
var verifier = new UpdatePackageVerifier(new Ed25519PackageSignatureVerifier(
    devKey is null ? [ReleaseSigningKeys.Current()] : [ReleaseSigningKeys.Current(), devKey]));
builder.Services.AddSingleton<IStagedUpdateInstaller>(sp => new StagedUpdateInstaller(
    verifier,
    new UpdateApplier(sp.GetRequiredService<ILogger<UpdateApplier>>()),
    new McpUpdateDrain(sp.GetRequiredService<IMcpProcessControl>(), TimeSpan.FromSeconds(30)),
    sp.GetRequiredService<IMcpProcessControl>(),
    new UpdateReplayRecord(updatesRoot),
    updatesRoot,
    installDir,
    sp.GetRequiredService<ILogger<StagedUpdateInstaller>>()));
builder.Services.AddSingleton<IGitHubReleaseSource>(new GitHubReleaseClient(http, "AiDevHelpers", "McpBridge"));
builder.Services.AddSingleton<IUpdateDownloader>(sp => new UpdateDownloader(
    http,
    new UpdateStager(updatesRoot, verifier, allowDevPackages: allowDev, HostVersion.Current, sp.GetRequiredService<ILogger<UpdateStager>>()),
    updatesRoot));

// Hosted services start in this order, each start awaited: the startup install runs before the supervisor starts MCP.Http.
builder.Services.AddHostedService(sp => new StartupUpdateService(
    sp.GetRequiredService<IStagedUpdateInstaller>(),
    HostVersion.Current,
    updatesRoot,
    UpdatesFolderAcl.Apply,
    sp.GetRequiredService<ILogger<StartupUpdateService>>(),
    allowDev,
    () => ServiceRecovery.EnsureFailureFlag("AiDevHelpers")));
builder.Services.AddHostedService<McpSupervisor>();

// The tray watchdog: keeps one tray running in each logged-on session. The tray exe sits beside the Host (Tray:Exe is unit 10).
var trayExe = TrayConfig.ResolveTrayExe(builder.Configuration, AppContext.BaseDirectory);
builder.Services.AddSingleton<ITrayProbe>(new ProcessTrayProbe(trayExe));
builder.Services.AddSingleton<ITrayLauncher>(sp => new TrayLauncher(sp.GetRequiredService<ISessionLauncher>(), trayExe));
// Quit records: the service writes them (SYSTEM-only folder); the tray reaches them over the pipe.
var trayQuitDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "tray-quit");
builder.Services.AddSingleton(new TrayQuitStore(trayQuitDir));
var trayHeartbeatDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "tray");
builder.Services.AddSingleton(sp => new TrayWatchdogCore(
    () => SessionFilter.ListSessions(), sp.GetRequiredService<ITrayProbe>(), sp.GetRequiredService<ITrayLauncher>(),
    () => sp.GetRequiredService<TrayHold>().IsHeld,
    new StoreQuitGate(sp.GetRequiredService<TrayQuitStore>()),
    new FileTrayHeartbeat(trayHeartbeatDir),
    (ITrayKiller)sp.GetRequiredService<ITrayProbe>(),
    TrayLogonSetting.Reader(new AiDevHelpers.Common.Logon.RegistryLogonRegistry()),
    msg => sp.GetRequiredService<ILogger<TrayWatchdog>>().LogInformation("{Message}", msg)));
builder.Services.AddHostedService<TrayWatchdog>();
builder.Services.AddHostedService<TrayPipeServer>();
builder.Services.AddHostedService(sp => new StagedUpdateWatcher(
    sp.GetRequiredService<IGitHubReleaseSource>(),
    sp.GetRequiredService<IUpdateDownloader>(),
    sp.GetRequiredService<IStagedUpdateInstaller>(),
    HostVersion.Current,
    code =>
    {
        ProcessStopper.Record("host exit", "staged update installed", "StagedUpdateWatcher");
        Environment.Exit(code);
    },
    sp.GetRequiredService<ILogger<StagedUpdateWatcher>>(),
    allowDevPackages: allowDev));
await builder.Build().RunAsync();
return 0;

/// <summary>Starts a process in a logged-on user's session. A test replaces it with a fake.</summary>
public interface ISessionLauncher
{
    Process? Start(uint session, string exe, string arguments, string workingDirectory);
}

/// <summary>The real launcher: the user's own token, so the process runs in that session and is not elevated.</summary>
public sealed class WindowsSessionLauncher : ISessionLauncher
{
    public Process? Start(uint session, string exe, string arguments, string workingDirectory) =>
        UserProcess.Start(new UserProcessStartInfo(exe, arguments, session, workingDirectory, HideWindow: true));
}

/// <summary>The restart policy: a bounded backoff, and a give-up after too many consecutive failures.</summary>
public static class RestartBackoff
{
    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(16), TimeSpan.FromSeconds(32), TimeSpan.FromSeconds(60),
    ];

    /// <summary>
    /// The wait for a delay table and a give-up count. Zero failures is an immediate start; reaching
    /// <paramref name="maxFailures"/> gives up. The last delay repeats.
    /// </summary>
    public static TimeSpan? Next(int consecutiveFailures, IReadOnlyList<TimeSpan> delays, int maxFailures)
    {
        if (consecutiveFailures <= 0)
        {
            return TimeSpan.Zero;
        }

        if (consecutiveFailures >= maxFailures)
        {
            return null;
        }

        return delays[Math.Min(consecutiveFailures - 1, delays.Count - 1)];
    }

    /// <summary>The wait before the next start, or null to stop trying (a crash loop).</summary>
    public static TimeSpan? Next(int consecutiveFailures)
    {
        if (consecutiveFailures <= 0)
        {
            return TimeSpan.Zero;
        }

        if (consecutiveFailures > MaxFailures)
        {
            return null;
        }

        return Delays[Math.Min(consecutiveFailures - 1, Delays.Length - 1)];
    }

    /// <summary>Consecutive failures before the supervisor gives up.</summary>
    public const int MaxFailures = 8;
}

/// <summary>
/// What the supervisor does when there is no user session to start in (at boot, before anyone has logged on). That is not a failure of
/// MCP.Http, so it never counts toward the give-up limit: the supervisor checks again after a short wait for as long as the service runs.
/// </summary>
public static class SupervisorPolicy
{
    private static readonly TimeSpan NoSessionFirstWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NoSessionMaxWait = TimeSpan.FromMinutes(1);

    /// <summary>The argument that makes MCP.Http run as the HTTP server. The service passes it; a program launched any other way does not serve.</summary>
    public const string ServeArguments = "--serve";

    /// <summary>Exit code of a process that another process ended (DBG_TERMINATE_PROCESS). It is not the program failing on its own.</summary>
    public const int ExternalTermination = 0x40010004;

    /// <summary>Pause after a process that another process ended, before it starts again. Stops a repeated outside kill from spinning.</summary>
    public static readonly TimeSpan ExternalTerminationDelay = TimeSpan.FromSeconds(5);

    /// <summary>Pause before a new round of starts once the give-up limit is reached. The supervisor keeps trying; it never stops for good.</summary>
    public static readonly TimeSpan GiveUpRetryDelay = TimeSpan.FromMinutes(5);

    /// <summary>How long a new session may take to show its shell before MCP.Http starts there anyway.</summary>
    public static readonly TimeSpan ShellWaitLimit = TimeSpan.FromMinutes(5);

    /// <summary>True when the exit came from another process ending it, so it is not counted as a failure.</summary>
    public static bool IsExternalTermination(int exitCode) => exitCode == ExternalTermination;

    /// <summary>A readable exit code for the log. Windows status codes are shown in hex as well.</summary>
    public static string DescribeExitCode(int exitCode) => exitCode switch
    {
        0 => "0 (exited normally)",
        ExternalTermination => $"0x{(uint)exitCode:X8} (ended by another process)",
        unchecked((int)0xC0000142) => $"0x{(uint)exitCode:X8} (DLL initialization failed)",
        unchecked((int)0xC0000005) => $"0x{(uint)exitCode:X8} (access violation)",
        _ => $"{exitCode} (0x{(uint)exitCode:X8})",
    };

    /// <summary>The wait before the next look for a logon: 5 s, doubling each time, capped at a minute.</summary>
    public static TimeSpan NoSessionDelay(int waitsSoFar)
    {
        var shift = Math.Min(waitsSoFar, 4);
        var seconds = NoSessionFirstWait.TotalSeconds * (1 << shift);
        return TimeSpan.FromSeconds(Math.Min(seconds, NoSessionMaxWait.TotalSeconds));
    }
}

/// <summary>Picks the session to start in: the console session when a user is logged on there, otherwise the first logged-on session.</summary>
public static class SessionChoice
{
    public static uint Choose(uint consoleSession, Func<uint, bool> hasUser, Func<uint> firstLoggedOn)
    {
        var console = UserSession.ChooseConsoleUserSession(consoleSession, hasUser);
        return console != UserSession.NoSession ? console : firstLoggedOn();
    }
}

/// <summary>Keeps one MCP.Http running in the user's session. A process that exits is started again after a backoff; a run that lasted
/// a minute resets the failure count. Stopping the service stops the process.</summary>
public sealed class McpSupervisor(
    ISessionLauncher launcher,
    IConfiguration configuration,
    ILogger<McpSupervisor> log,
    McpHold hold,
    Func<uint>? chooseSession = null,
    Func<uint, bool>? shellReady = null) : BackgroundService
{
    private static readonly TimeSpan HealthyRun = TimeSpan.FromMinutes(1);

    // A new session is not used until its shell (explorer.exe) runs: a start during logon failed with "DLL initialization failed".
    private static bool DefaultShellReady(uint session) =>
        System.Diagnostics.Process.GetProcessesByName("explorer").Any(process => process.SessionId == session);

    private readonly Func<uint, bool> _shellReady = shellReady ?? DefaultShellReady;
    private readonly Func<uint> _chooseSession = chooseSession ?? (() => SessionChoice.Choose(UserSession.ActiveConsoleSession(), s => UserSession.GetUserSid(s) is not null, UserSession.FindFirstLoggedOnSession));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var exe = configuration["Mcp:Exe"] ?? Path.Combine(AppContext.BaseDirectory, "AiDevHelpers.MCP.Http.exe");
        var folder = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory;
        var failures = 0;
        var noSessionWaits = 0;
        var readySession = UserSession.NoSession;
        DateTime? shellWait = null;
        var shellWaits = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            if (hold.IsHeld)
            {
                // An update is applying: MCP.Http stays down until it is released.
                log.LogInformation("{Exe} is held for an update; not starting it.", exe);
                await hold.WhenChangedFrom(true).WaitAsync(stoppingToken);
                continue;
            }

            var session = _chooseSession();
            var started = DateTime.UtcNow;
            if (session == UserSession.NoSession)
            {
                // Nobody is logged on yet: wait and look again. This is not a failure and never ends the supervisor.
                // The wait backs off to a minute and is logged once, not on every look.
                if (noSessionWaits == 0)
                {
                    log.LogInformation("No user session to start {Exe} in yet; checking again, backing off to one minute.", exe);
                }
                await PauseAsync(SupervisorPolicy.NoSessionDelay(noSessionWaits), stoppingToken);
                noSessionWaits++;
                continue;
            }

            noSessionWaits = 0;

            if (session != readySession)
            {
                shellWait ??= DateTime.UtcNow;
                if (!_shellReady(session) && DateTime.UtcNow - shellWait.Value < SupervisorPolicy.ShellWaitLimit)
                {
                    if (shellWaits == 0)
                    {
                        log.LogInformation("Session {Session} has no shell yet; waiting before starting {Exe}.", session, exe);
                    }
                    await PauseAsync(SupervisorPolicy.NoSessionDelay(shellWaits), stoppingToken);
                    shellWaits++;
                    continue;
                }

                readySession = session;
                shellWait = null;
                shellWaits = 0;
            }

            var process = launcher.Start(session, exe, SupervisorPolicy.ServeArguments, folder);
            if (process is null)
            {
                // A session exists but the start failed: that is a failure and counts toward the give-up limit.
                log.LogWarning("Could not start {Exe} in session {Session}; trying again.", exe, session);
                failures++;
            }
            else
            {
                log.LogInformation("Started {Exe} (pid {Pid}) in session {Session}.", exe, process.Id, session);
                hold.Attach(process);
                try
                {
                    if (await WaitForExitOrHoldAsync(process, stoppingToken))
                    {
                        // A hold stopped it for an update. That is not a failure, so the count is left alone.
                        StopProcess(process);
                        await process.WaitForExitAsync(stoppingToken);
                        log.LogInformation("{Exe} stopped for an update.", exe);
                        continue;
                    }

                    log.LogWarning("{Exe} exited with code {Code}.", exe, process.HasExited ? SupervisorPolicy.DescribeExitCode(process.ExitCode) : "unknown");
                    if (process.HasExited && SupervisorPolicy.IsExternalTermination(process.ExitCode))
                    {
                        // Another process ended it. That is not a failure of the program, so the count is left alone.
                        log.LogWarning("{Exe} was ended by another process; it is not counted as a failure.", exe);
                        await PauseAsync(SupervisorPolicy.ExternalTerminationDelay, stoppingToken);
                        continue;
                    }
                }
                catch (OperationCanceledException)
                {
                    StopProcess(process);
                    return;
                }

                failures = DateTime.UtcNow - started >= HealthyRun ? 0 : failures + 1;
            }

            var delay = RestartBackoff.Next(failures);
            if (delay is null)
            {
                // Never stop for good: a stopped supervisor leaves MCP.Http down until the service restarts. Try again after a pause.
                log.LogError("{Exe} failed {Failures} times in a row; trying again in {Minutes} minutes.", exe, failures, SupervisorPolicy.GiveUpRetryDelay.TotalMinutes);
                failures = 0;
                await PauseAsync(SupervisorPolicy.GiveUpRetryDelay, stoppingToken);
                continue;
            }

            await PauseAsync(delay.Value, stoppingToken);
        }
    }

    // Returns true when a hold asked for the process to stop; false when it exited on its own.
    private async Task<bool> WaitForExitOrHoldAsync(Process process, CancellationToken ct)
    {
        Task exit = process.WaitForExitAsync(ct);
        while (!exit.IsCompleted)
        {
            if (hold.IsHeld)
            {
                return true;
            }

            await Task.WhenAny(exit, hold.WhenChangedFrom(false));
        }

        // A cancelled wait completes too; it must not read as an exit (the process is still running).
        ct.ThrowIfCancellationRequested();
        return false;
    }


    // A backoff wait ends early when a hold starts, so the next pass waits on the hold instead of sleeping.
    private async Task PauseAsync(TimeSpan delay, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task pause = Task.Delay(delay, cts.Token);
        await Task.WhenAny(pause, hold.WhenChangedFrom(false));
        cts.Cancel();
        try
        {
            await pause;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Cut short by a hold, not by the service stopping.
        }
    }

    private static void StopProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                ProcessStopper.Kill(process, "tray process stop");
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }
}
