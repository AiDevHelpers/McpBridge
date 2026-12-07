using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace AiDevHelpers.Tray;

/// <summary>The Config tab: the global settings form, and the settings files for the global scope and each open solution, read-only with secrets masked.</summary>
public partial class StatusWindow
{
    private ConfigViewModel? _config;

    private void InitializeConfigTab(ConfigViewModel config)
    {
        _config = config;
        ConfigTab.Header = Strings.Get("TabConfig");
        ConfigSecretsNote.Text = Strings.Get("ConfigSecretsNote");
        ConfigEmptyText.Text = Strings.Get("ConfigEmpty");
        ConfigSelectHint.Text = Strings.Get("ConfigSelectHint");
        ConfigLabelColumn.Header = Strings.Get("ConfigColLabel");
        ConfigPathColumn.Header = Strings.Get("ConfigColPath");
        ConfigStatusColumn.Header = Strings.Get("ConfigColStatus");

        ConfigGrid.ItemsSource = config.Rows;
        ConfigContentBox.SetBinding(TextBox.TextProperty, new Binding(nameof(ConfigViewModel.SelectedContent)) { Source = config, Mode = BindingMode.OneWay });
        config.PropertyChanged += OnConfigChanged;
        RefreshConfigEmpty();
        InitializeConfigForm();
    }

    private void OnConfigChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConfigViewModel.IsEmpty))
        {
            RefreshConfigEmpty();
        }
    }

    private void RefreshConfigEmpty() =>
        ConfigEmptyText.Visibility = _config is { IsEmpty: true } ? Visibility.Visible : Visibility.Collapsed;

    private void ConfigGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_config is not null)
        {
            _config.Selected = ConfigGrid.SelectedItem as ConfigFileRow;
        }
    }
}
