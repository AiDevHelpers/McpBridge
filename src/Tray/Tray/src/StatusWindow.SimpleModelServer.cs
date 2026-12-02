using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;

namespace AiDevHelpers.Tray;

/// <summary>The SimpleModelServer section of the Services page: its status, and Install from the latest release.</summary>
public partial class StatusWindow
{
    private readonly SimpleModelServerDownloader _smsDownloader = new(new HttpClient());
    private bool _smsBusy;

    private void InitializeSimpleModelServer()
    {
        SmsSectionLabel.Text = Strings.Get("SmsSectionTitle");
        SmsInstallButton.Content = Strings.Get("SmsInstall");
        RefreshSimpleModelServer();
    }

    private void RefreshSimpleModelServer()
    {
        var status = SimpleModelServerDownloader.ServiceStatus();
        SmsStatusText.Text = Strings.Format("SmsStatus", status?.ToString() ?? Strings.Get("SmsNotInstalled"));
        SmsInstallButton.IsEnabled = !_smsBusy;
    }

    private async void SmsInstall_Click(object sender, RoutedEventArgs e) => await InstallSimpleModelServerAsync().ConfigureAwait(true);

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
