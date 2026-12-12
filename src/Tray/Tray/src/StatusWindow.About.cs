using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Navigation;
using AiDevHelpers.Helpers.LogSink;

namespace AiDevHelpers.Tray;

/// <summary>The About tab: version and build, the version of each part, links, the log folder, and a diagnostics copy.</summary>
public partial class StatusWindow
{
    private Func<string>? _diagnostics;

    private void InitializeAboutTab(AboutInfo about, Func<string> diagnostics)
    {
        _diagnostics = diagnostics;
        AboutTab.Header = Strings.Get("AboutTab");
        AboutVersionText.Text = $"{Strings.Get("AboutVersionLabel")} {about.Version}";
        AboutBuiltText.Text = about.Built is { } built
            ? $"{Strings.Get("AboutBuiltLabel")} {built.ToString("g", CultureInfo.CurrentCulture)}"
            : string.Empty;
        AboutComponentColumn.Header = Strings.Get("AboutColComponent");
        AboutVersionColumn.Header = Strings.Get("AboutColVersion");
        AboutGrid.ItemsSource = about.Components.Select(c => new AboutRow(c.Name, c.Found ? c.Version ?? Strings.Get("AboutVersionUnknown") : Strings.Get("AboutNotFound"))).ToList();
        AboutLinks.ItemsSource = about.Links.Select(l => new AboutLinkRow(l.Label, new Uri(l.Url))).ToList();
        AboutOpenLogsButton.Content = Strings.Get("AboutOpenLogs");
        AboutCopyButton.Content = Strings.Get("AboutCopyDiagnostics");
    }

    private sealed record AboutRow(string Name, string VersionText);

    private sealed record AboutLinkRow(string Label, Uri Url);

    private void AboutLink_Navigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        e.Handled = true;
    }

    private void AboutOpenLogs_Click(object sender, RoutedEventArgs e)
    {
        var folder = LogFolders.Default;
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = true })?.Dispose();
    }

    private void AboutCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_diagnostics is null)
        {
            return;
        }

        Clipboard.SetText(_diagnostics());
        AboutMessage.Text = Strings.Get("AboutCopied");
    }
}
