using System.IO;
using System.Windows;
using AiDevHelpers.Tray;
using AiDevHelpers.Tray.Contracts;

namespace AiDevHelpers.Tray;

/// <summary>Starts the tray: one instance per user, a crash-loop check, then the WPF message loop.</summary>
public static class TrayEntry
{
    private const string MutexName = @"Local\AiDevHelpers.Tray";

    [STAThread]
    public static int Run()
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var first);
        if (!first)
        {
            // Another tray is already running for this user; it owns the icon and the approval pipe.
            return 0;
        }

        var crashes = new CrashLoopGuard(CrashFile(), maxCrashes: 3, window: TimeSpan.FromMinutes(5));
        if (crashes.IsTripped(DateTime.UtcNow))
        {
            MessageBox.Show(
                Strings.Get("CrashStopped"),
                "AiDevHelpers",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return TrayExitCodes.CrashGuardTripped;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            crashes.RecordCrash(DateTime.UtcNow);
            e.Handled = false;
        };

        var brokerCts = new CancellationTokenSource();
        // The tray is built in Startup: WPF installs the UI thread's SynchronizationContext when Run starts, and the view model needs it.
        TrayApp? tray = null;
        app.Startup += (_, _) =>
        {
            tray = new TrayApp();
            _ = tray.RunApprovalsAsync();
            _ = tray.RunSecretPromptsAsync();
            StartHeartbeat();
            StartBrokerWatchdog(brokerCts.Token);
            // A tray the user starts after Quit re-arms the watchdog for this session.
            QuitClient.Send(AiDevHelpers.Tray.Contracts.TrayVerb.Started);
        };
        app.Exit += (_, _) =>
        {
            brokerCts.Cancel();
            tray?.Dispose();
        };
        return app.Run();
    }

    // Beats every 15 seconds on the UI thread, so a wedged UI stops the beat and the service sees a hung tray.
    private static void StartHeartbeat()
    {
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
        if (sid is null)
        {
            return;
        }

        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "tray");
        var writer = new HeartbeatWriter(root, sid);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        timer.Tick += (_, _) =>
        {
            try
            {
                writer.Beat();
            }
            catch (IOException)
            {
                // The next beat tries again; a missed beat only matters if it keeps failing, which the service sees as a hang.
            }
        };
        writer.Beat();
        timer.Start();
    }

    // The tray's own broker watchdog: the first check may show the elevation prompt once, at logon; a decline is not asked again.
    private static void StartBrokerWatchdog(CancellationToken ct)
    {
        var scriptHelper = AiDevHelpers.Core.ConfigRepository.FromEnvironment().ScriptHelper;
        var trayExe = Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", "AiDevHelpers", "AiDevHelpers.Tray.exe");
        // The elevation prompt follows the run-at-login setting: with it off, the watchdog asks nothing.
        var watchdog = new BrokerWatchdog(
            token => AiDevHelpers.ScriptHelper.Core.BrokerSession.ForInstall(scriptHelper).EnsureRunningAsync(token),
            () => new RunAtLogin(new RegistryRunKey(), trayExe).IsEnabled);
        _ = Task.Run(() => watchdog.RunAsync(ct), ct);
    }

    private static string CrashFile()
    {
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Path.GetTempPath();
        return Path.Combine(local, "AiDevHelpers", "tray", "crashes.txt");
    }
}

