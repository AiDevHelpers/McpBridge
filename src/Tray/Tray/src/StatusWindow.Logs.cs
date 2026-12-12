using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AiDevHelpers.Tray;

/// <summary>The Logs tab: pick a channel, follow it live (pause, auto-scroll), filter it, clear or export the view, and open the log folder.</summary>
public partial class StatusWindow
{
    private LogsViewModel? _logs;
    private DispatcherTimer? _logTimer;

    private void InitializeLogsTab(LogsViewModel logs)
    {
        _logs = logs;
        LogsTab.Header = Strings.Get("TabLogs");
        LogsChannelLabelText.Text = Strings.Get("LogsChannelLabel");
        LogsSearchLabelText.Text = Strings.Get("LogsSearchLabel");
        LogsRefreshButton.Content = Strings.Get("LogsRefresh");
        LogsOpenFolderButton.Content = Strings.Get("LogsOpenFolder");
        LogsRegexBox.Content = Strings.Get("LogsRegex");
        LogsFromLabelText.Text = Strings.Get("LogsFrom");
        LogsToLabelText.Text = Strings.Get("LogsTo");
        LogsPauseButton.Content = Strings.Get("LogsPause");
        LogsClearButton.Content = Strings.Get("LogsClear");
        LogsExportButton.Content = Strings.Get("LogsExport");
        LogsAutoScrollBox.Content = Strings.Get("LogsAutoScroll");
        LogsLevelLabelText.Text = Strings.Get("LogsLevel");
        LogsLevelBox.ItemsSource = new[] { Strings.Get("LogsLevelAll"), "DBG", "INF", "WRN", "ERR", "CRT" };
        LogsLevelBox.SelectedIndex = 0;
        LogsChannelBox.ItemsSource = logs.Channels;
        LogsList.ItemsSource = logs.Lines;
        LogsMessage.Text = logs.Channels.Count == 0 ? Strings.Get("LogsNoFiles") : Strings.Get("LogsNoChannel");
        logs.Lines.CollectionChanged += (_, _) => ScrollLogsToEnd();
        logs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LogsViewModel.FilterError) && logs.FilterError is not null)
            {
                LogsMessage.Text = logs.FilterError;
            }
        };
        _logTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _logTimer.Tick += (_, _) => logs.Tick();
        _logTimer.Start();
    }

    private void LogsLevel_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_logs is not null)
        {
            _logs.MinLevel = LogsLevelBox.SelectedIndex <= 0 ? null : LogsLevelBox.SelectedItem as string;
        }
    }

    private void LogsFilterOption_Click(object sender, RoutedEventArgs e)
    {
        if (_logs is not null)
        {
            _logs.UseRegex = LogsRegexBox.IsChecked == true;
        }
    }

    private void LogsTime_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_logs is null)
        {
            return;
        }

        var from = ParseLogsTime(LogsFromBox.Text, out var fromOk);
        var to = ParseLogsTime(LogsToBox.Text, out var toOk);
        if (!fromOk || !toOk)
        {
            LogsMessage.Text = Strings.Get("LogsTimeInvalid");
            return;
        }

        _logs.From = from;
        _logs.To = to;
    }

    private static DateTime? ParseLogsTime(string text, out bool ok)
    {
        ok = true;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (DateTime.TryParseExact(text.Trim(), Strings.Get("LogsTimeFormat"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
        {
            return value;
        }

        ok = false;
        return null;
    }

    private void LogsPause_Click(object sender, RoutedEventArgs e)
    {
        if (_logs is null)
        {
            return;
        }

        _logs.Paused = !_logs.Paused;
        LogsPauseButton.Content = Strings.Get(_logs.Paused ? "LogsResume" : "LogsPause");
    }

    private void LogsClear_Click(object sender, RoutedEventArgs e) => _logs?.ClearView();

    private void LogsExport_Click(object sender, RoutedEventArgs e)
    {
        if (_logs is null)
        {
            return;
        }

        var path = _logs.Export();
        LogsMessage.Text = string.Format(CultureInfo.CurrentCulture, Strings.Get("LogsExported"), path);
    }

    private void ScrollLogsToEnd()
    {
        if (LogsAutoScrollBox.IsChecked == true && LogsList.Items.Count > 0)
        {
            LogsList.ScrollIntoView(LogsList.Items[^1]);
        }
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
