using AiDevHelpers.Common;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Tray.Contracts;

namespace AiDevHelpers.Tray;

/// <summary>The SimpleModelServer section of the Services page: its status, and Install from the latest release.</summary>
public partial class StatusWindow
{
    private readonly SimpleModelServerDownloader _smsDownloader = new(new HttpClient());
    private bool _smsBusy;
    private SimpleModelServerState _smsVersionState = SimpleModelServerState.Missing;
    private SimpleModelServerAction _smsAction = SimpleModelServerAction.None;

    private const string SmsServiceName = "SimpleModelServer";

    private readonly WindowsServiceControl _smsControl = new(SmsServiceName);
    private bool _smsStartModeLoading;

    private void InitializeSimpleModelServer()
    {
        var title = Strings.Get("SmsSectionTitle");
        SmsServicePage.Title = title;
        SmsStartButton.Content = Strings.Get("ServiceStart");
        SmsStopButton.Content = Strings.Get("ServiceStop");
        SmsRestartButton.Content = Strings.Get("ServiceRestart");
        _smsStartModeLoading = true;
        SmsStartModeBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ServiceStartAutomatic"), Tag = ServiceStartType.Automatic });
        SmsStartModeBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ServiceStartManual"), Tag = ServiceStartType.Manual });
        SmsStartModeBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ServiceStartDisabled"), Tag = ServiceStartType.Disabled });
        _smsStartModeLoading = false;
        SmsInstallButton.Content = Strings.Get("SmsInstall");
        SmsReinstallButton.Content = Strings.Get("SmsReinstall");
        SmsUninstallButton.Content = Strings.Get("SmsUninstall");
        SmsVersionLabel.Text = Strings.Get("VersionLabel") + " ";
        McpVersionLabel.Text = Strings.Get("VersionLabel") + " ";
        UpdatesTab.Header = Strings.Get("TabUpdates");
        UpdatesVersionsHeading.Text = Strings.Get("VersionsSection");
        UpdatesTodoText.Text = Strings.Get("UpdatesTodo");
        RefreshSimpleModelServer();
        _ = RefreshVersionsAsync();
    }

    /// <summary>
    /// Reads the versions for the Services and Updates pages: SimpleModelServer from its API, the extensions from the records they
    /// write. Called when the window opens and after a SimpleModelServer action; it does not poll.
    /// </summary>
    private async Task RefreshVersionsAsync()
    {
        var smsVersion = await SimpleModelServerDownloader.ReportedVersionAsync(_versionHttp, CancellationToken.None).ConfigureAwait(true);
        // The latest GitHub release is the bar. If GitHub cannot be reached, nothing is treated as outdated (Current).
        var latest = await LatestSimpleModelServerVersionAsync().ConfigureAwait(true);
        _smsVersionState = SimpleModelServerStatus.Evaluate(smsVersion, latest ?? "0.0.0");
        RefreshSimpleModelServer();
        var records = ComponentVersionStore.ReadAll(ComponentVersionStore.DefaultFolder);
        string Record(string component) =>
            records.FirstOrDefault(r => ComponentVersionStore.KeyFor(r.Component) == ComponentVersionStore.KeyFor(component))?.Version
            ?? Strings.Get("VersionNotReported");

        SmsVersionText.Text = smsVersion ?? Strings.Get("VersionNotRunning");
        var extensions = string.Join(Environment.NewLine,
            Strings.Format("VersionVisualStudio", Record("VisualStudio")),
            Strings.Format("VersionVsCode", Record("VsCode")),
            Strings.Format("VersionVsCodeInsiders", Record("VsCodeInsiders")));
        ExtensionsVersionsText.Text = extensions;
        var mcpVersion = await ReadMcpVersionAsync().ConfigureAwait(true);
        McpVersionText.Text = mcpVersion ?? Strings.Get("VersionNotRunning");
        var trayVersion = (typeof(AboutInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty).Split('+')[0];
        UpdatesVersionsText.Text = string.Join(Environment.NewLine,
            Strings.Format("VersionTray", trayVersion),
            Strings.Format("VersionSimpleModelServer", SmsVersionText.Text),
            Strings.Format("VersionMcpServer", mcpVersion ?? Strings.Get("VersionNotRunning")),
            extensions);
    }

    private static readonly HttpClient _versionHttp = new() { Timeout = TimeSpan.FromSeconds(2) };
    private static readonly HttpClient _latestHttp = new() { Timeout = TimeSpan.FromSeconds(10) };

    /// <summary>The newest SimpleModelServer release on GitHub, or null when it cannot be read.</summary>
    private static async Task<string?> LatestSimpleModelServerVersionAsync()
    {
        try
        {
            var release = await new SimpleModelServerDownloader(_latestHttp).GetLatestAsync(CancellationToken.None).ConfigureAwait(false);
            return release?.Version;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>The version the running MCP server reports from /healthz, or null when it is not running or does not answer.</summary>
    private static async Task<string?> ReadMcpVersionAsync()
    {
        try
        {
            var port = McpPortSettings.Read(McpPortSettings.DefaultPath);
            using var response = await _versionHttp.GetAsync($"http://127.0.0.1:{port}/healthz").ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            return document.RootElement.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String
                ? version.GetString()
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Re-reads the service state and enables only the actions that state allows.</summary>
    private void RefreshSimpleModelServer()
    {
        var state = ServiceStatus.Read(SmsServiceName);
        var installed = state != ServiceState.NotInstalled;
        SmsStateText.Text = installed ? state.ToString() : Strings.Get("SmsNotInstalled");
        SmsStateDot.Fill = state switch
        {
            ServiceState.Running => Brushes.SeaGreen,
            ServiceState.Transitioning => Brushes.Goldenrod,
            ServiceState.Stopped => Brushes.Firebrick,
            _ => Brushes.Gray,
        };
        SmsStartButton.IsEnabled = !_smsBusy && state == ServiceState.Stopped;
        SmsStopButton.IsEnabled = !_smsBusy && state == ServiceState.Running;
        SmsRestartButton.IsEnabled = !_smsBusy && state == ServiceState.Running;
        SmsStartModeBox.IsEnabled = !_smsBusy && installed;
        _smsAction = SimpleModelServerActions.Choose(_smsVersionState, state);
        SmsInstallButton.Content = Strings.Get(_smsAction switch
        {
            SimpleModelServerAction.Upgrade => "SmsUpgrade",
            SimpleModelServerAction.Repair => "SmsRepair",
            _ => "SmsInstall",
        });
        SmsInstallButton.IsEnabled = !_smsBusy && _smsAction is SimpleModelServerAction.Install or SimpleModelServerAction.Upgrade or SimpleModelServerAction.Repair;
        // Reinstall runs the latest release's installer over an existing install, so it needs the service installed and not changing.
        SmsReinstallButton.IsEnabled = !_smsBusy && installed && state != ServiceState.Transitioning;
        SmsUninstallButton.IsEnabled = !_smsBusy && installed && state != ServiceState.Transitioning;
        SyncSmsStartMode();
    }

    private void SyncSmsStartMode()
    {
        var type = ServiceStatus.StartType(SmsServiceName);
        if (type is null)
        {
            return;
        }

        _smsStartModeLoading = true;
        SmsStartModeBox.SelectedIndex = type switch
        {
            ServiceStartType.Automatic => 0,
            ServiceStartType.Manual => 1,
            _ => 2,
        };
        _smsStartModeLoading = false;
    }

    private void SmsStart_Click(object sender, RoutedEventArgs e) => _ = RunSmsServiceAsync(ServiceAction.Start);

    private void SmsStop_Click(object sender, RoutedEventArgs e) => _ = RunSmsServiceAsync(ServiceAction.Stop);

    private void SmsRestart_Click(object sender, RoutedEventArgs e) => _ = RunSmsServiceAsync(ServiceAction.Restart);

    private void SmsStartMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_smsStartModeLoading || SmsStartModeBox.SelectedItem is not ComboBoxItem { Tag: ServiceStartType type })
        {
            return;
        }

        var action = type switch
        {
            ServiceStartType.Automatic => ServiceAction.StartupAutomatic,
            ServiceStartType.Manual => ServiceAction.StartupManual,
            _ => ServiceAction.StartupDisabled,
        };
        _ = RunSmsServiceAsync(action);
    }

    /// <summary>Records the user stop request, then stops the SimpleModelServer service.</summary>
    private void StopSmsRecorded()
    {
        ProcessStopper.Record("stop SimpleModelServer", "user stop request");
        _smsControl.Stop();
    }

    /// <summary>Runs a start, stop, restart or startup change on the SimpleModelServer service and reports the result.</summary>
    private async Task RunSmsServiceAsync(ServiceAction action)
    {
        if (_smsBusy)
        {
            return;
        }

        _smsBusy = true;
        RefreshSimpleModelServer();
        try
        {
            Action work = action switch
            {
                ServiceAction.Start => () => _smsControl.Start(),
                ServiceAction.Stop => StopSmsRecorded,
                ServiceAction.Restart => () => _smsControl.Restart(),
                ServiceAction.StartupAutomatic => () => _smsControl.SetStartMode(ServiceStartType.Automatic),
                ServiceAction.StartupManual => () => _smsControl.SetStartMode(ServiceStartType.Manual),
                _ => () => _smsControl.SetStartMode(ServiceStartType.Disabled),
            };
            await Task.Run(work).ConfigureAwait(true);
            SmsStatusText.Text = Strings.Format("ActionDone", ActionLabel.Of(action));
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or TimeoutException)
        {
            SmsStatusText.Text = Strings.Format("ActionFailed", ActionLabel.Of(action), ex.Message);
        }
        finally
        {
            _smsBusy = false;
            RefreshSimpleModelServer();
            _ = RefreshVersionsAsync();
        }
    }

    private async void SmsInstall_Click(object sender, RoutedEventArgs e)
    {
        // Repair restarts the service only (decision D2); Install and Upgrade run the latest release's installer (D3).
        if (_smsAction == SimpleModelServerAction.Repair)
        {
            await RunSmsServiceAsync(ServiceAction.Restart).ConfigureAwait(true);
            return;
        }

        await InstallSimpleModelServerAsync().ConfigureAwait(true);
    }

    private async void SmsReinstall_Click(object sender, RoutedEventArgs e) => await InstallSimpleModelServerAsync().ConfigureAwait(true);

    private async void SmsUninstall_Click(object sender, RoutedEventArgs e)
    {
        _smsBusy = true;
        RefreshSimpleModelServer();
        try
        {
            await _services.RunSmsUninstallAsync().ConfigureAwait(true);
        }
        finally
        {
            _smsBusy = false;
            RefreshSimpleModelServer();
            _ = RefreshVersionsAsync();
        }
    }

    private async Task InstallSimpleModelServerAsync()
    {
        if (_smsBusy)
        {
            return;
        }

        _smsBusy = true;
        SmsInstallButton.IsEnabled = false;
        try
        {
            SmsStatusText.Text = Strings.Get("SmsChecking");
            var release = await _smsDownloader.GetLatestAsync(CancellationToken.None).ConfigureAwait(true);
            if (release is null)
            {
                SmsStatusText.Text = Strings.Get("SmsNoRelease");
                return;
            }

            SmsStatusText.Text = Strings.Format("SmsDownloading", release.Version);
            var folder = Path.Combine(Path.GetTempPath(), "AiDevHelpers", "SimpleModelServer", release.Version);
            var installer = await _smsDownloader.DownloadVerifiedAsync(release, folder, CancellationToken.None).ConfigureAwait(true);

            SmsStatusText.Text = Strings.Format("SmsInstalling", release.Version);
            var code = await SimpleModelServerDownloader.RunInstallerAsync(installer, CancellationToken.None).ConfigureAwait(true);
            SmsStatusText.Text = code == 0
                ? Strings.Format("SmsInstalled", release.Version)
                : Strings.Format("SmsInstallExit", code);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or InvalidOperationException or Win32Exception or TaskCanceledException)
        {
            SmsStatusText.Text = Strings.Format("SmsFailed", ex.Message);
        }
        finally
        {
            _smsBusy = false;
            RefreshSimpleModelServer();
        }
    }
}
