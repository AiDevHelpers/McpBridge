using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace AiDevHelpers.Tray;

/// <summary>The Logs tab: pick a channel, filter its last lines, refresh, and open the log folder.</summary>
public partial class StatusWindow
{
    private LogsViewModel? _logs;

    private void InitializeLogsTab(LogsViewModel logs)
    {
        _logs = logs;
        LogsTab.Header = Strings.Get("TabLogs");
        LogsChannelLabelText.Text = Strings.Get("LogsChannelLabel");
        LogsSearchLabelText.Text = Strings.Get("LogsSearchLabel");
        LogsRefreshButton.Content = Strings.Get("LogsRefresh");
        LogsOpenFolderButton.Content = Strings.Get("LogsOpenFolder");
        LogsChannelBox.ItemsSource = logs.Channels;
        LogsList.ItemsSource = logs.Lines;
        LogsMessage.Text = logs.Channels.Count == 0 ? Strings.Get("LogsNoFiles") : Strings.Get("LogsNoChannel");
    }

    private void LogsChannel_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_logs is null)
        {
            return;
        }

        _logs.SelectedChannel = LogsChannelBox.SelectedItem as string;
        _logs.Load();
        LogsMessage.Text = _logs.SelectedChannel is null ? Strings.Get("LogsNoChannel") : string.Empty;
    }

    private void LogsSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_logs is not null)
        {
            _logs.SearchText = LogsSearchBox.Text;
        }
    }

    private void LogsRefresh_Click(object sender, RoutedEventArgs e) => _logs?.Load();

    private void LogsOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_logs is null)
        {
            return;
        }

        Directory.CreateDirectory(_logs.Directory);
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { _logs.Directory }, UseShellExecute = true })?.Dispose();
    }
}
