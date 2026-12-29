using AiDevHelpers.Common;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.Tray;

/// <summary>The Settings tab: edits the global file or a repo's file, one toggle per key.</summary>
public partial class StatusWindow
{
    private SettingsTabModel? _settingsModel;
    private bool _restartPending;
    private bool _loadingSettings;
    private Func<IReadOnlyList<string>> _recentRepos = () => [];

    private void InitializeSettingsTab()
    {
        SettingsTab.Header = Strings.Get("TabSettings");
        ScopeBox.Items.Add(new ComboBoxItem { Content = Strings.Get("SettingsScopeGlobal"), Tag = false });
        ScopeBox.Items.Add(new ComboBoxItem { Content = Strings.Get("SettingsScopeRepo"), Tag = true });
        ScopeBox.SelectedIndex = 0;
        ScopeBox.SelectionChanged += (_, _) => ReloadSettings();
        RepoRootBox.TextChanged += (_, _) => ReloadSettings();
        RepoRootBox.ToolTip = Strings.Get("SettingsRepoRootLabel");
        RecentReposBox.DropDownOpened += (_, _) => FillRecentRepos();
        RecentReposBox.SelectionChanged += (_, _) =>
        {
            if (RecentReposBox.SelectedItem is string repo)
            {
                RepoRootBox.Text = repo;
            }
        };
        FillRecentRepos();
        ReloadSettings();
    }

    private void FillRecentRepos()
    {
        RecentReposBox.ItemsSource = _recentRepos();
    }

    private void ReloadSettings()
    {
        var repoScope = ScopeBox.SelectedItem is ComboBoxItem { Tag: true };
        var repoRoot = repoScope ? RepoRootBox.Text.Trim() : null;
        RepoRootBox.IsEnabled = repoScope;

        SettingsPanel.Children.Clear();
        if (repoScope && string.IsNullOrEmpty(repoRoot))
        {
            SettingsPanel.Children.Add(new TextBlock { Text = Strings.Get("SettingsNeedRepo"), TextWrapping = TextWrapping.Wrap });
            _settingsModel = null;
            return;
        }

        _settingsModel = new SettingsTabModel(SettingsLocations.Global(), repoRoot);
        _loadingSettings = true;
        try
        {
            if (_restartPending)
            {
                SettingsPanel.Children.Add(new TextBlock { Text = Strings.Get("SettingsRestartPending"), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold });
            }

            if (repoRoot is not null)
            {
                SettingsPanel.Children.Add(BuildRepoEditionRow(repoRoot));
            }

            foreach (var row in _settingsModel.Rows())
            {
                SettingsPanel.Children.Add(BuildSettingRow(row));
            }
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private StackPanel BuildSettingRow(SettingRow row)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        line.Children.Add(new TextBlock
        {
            Text = Strings.Get(SettingsTabModel.LabelResource(row.Key)),
            Width = 240,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var box = new ComboBox { Width = 110, Margin = new Thickness(0, 0, 8, 0) };
        box.Items.Add(new ComboBoxItem { Content = Strings.Get("SettingInherit"), Tag = string.Empty });
        box.Items.Add(new ComboBoxItem { Content = Strings.Get("SettingOn"), Tag = "true" });
        box.Items.Add(new ComboBoxItem { Content = Strings.Get("SettingOff"), Tag = "false" });
        var shown = row.State == OverrideState.Inherited ? string.Empty : row.Value;
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(item => (string)item.Tag! == shown);
        box.SelectionChanged += (_, _) =>
        {
            if (!_loadingSettings && box.SelectedItem is ComboBoxItem { Tag: string chosen })
            {
                ApplySetting(row.Key, chosen.Length == 0 ? null : chosen);
            }
        };
        line.Children.Add(box);

        line.Children.Add(new TextBlock
        {
            Text = Strings.Format("SettingsEffective", Strings.Get(row.Value == "true" ? "SettingOn" : "SettingOff")),
            VerticalAlignment = VerticalAlignment.Center,
        });
        return line;
    }

    /// <summary>The repo's Visual Studio edition: Follow the global setting, Normal, or Insiders. Saved to the repo's .aidevhelpers\settings.json.</summary>
    private StackPanel BuildRepoEditionRow(string repoRoot)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        line.Children.Add(new TextBlock
        {
            Text = Strings.Get("EditionRepoLabel"),
            Width = 240,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var box = new ComboBox { Width = 260, Margin = new Thickness(0, 0, 8, 0) };
        box.Items.Add(new ComboBoxItem { Content = Strings.Get("EditionFollow"), Tag = RepoEditionChoice.Follow });
        box.Items.Add(new ComboBoxItem { Content = Strings.Get("EditionNormal"), Tag = "Normal" });
        box.Items.Add(new ComboBoxItem { Content = Strings.Get("EditionInsiders"), Tag = "Insiders" });
        var saved = RepoOverrides.ReadEdition(repoRoot);
        var shown = RepoEditionChoice.FromSaved(saved);
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(item => (string)item.Tag! == shown);
        box.SelectionChanged += (_, _) =>
        {
            if (!_loadingSettings && box.SelectedItem is ComboBoxItem { Tag: string choice })
            {
                try
                {
                    RepoOverrides.WriteEdition(repoRoot, RepoEditionChoice.ToSaved(choice));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    MessageBox.Show(Strings.Format("SettingsSaveFailed", ex.Message), Strings.Get("AppName"), MessageBoxButton.OK, MessageBoxImage.Error);
                    ReloadSettings();
                }
            }
        };
        line.Children.Add(box);
        return line;
    }

    private void ApplySetting(string key, string? value)
    {
        if (_settingsModel is null)
        {
            return;
        }

        try
        {
            _settingsModel.Apply(key, value);
            _restartPending |= _settingsModel.RestartPending;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or PluginSettingException)
        {
            MessageBox.Show(Strings.Format("SettingsSaveFailed", ex.Message), Strings.Get("AppName"), MessageBoxButton.OK, MessageBoxImage.Error);
        }

        ReloadSettings();
    }
}

