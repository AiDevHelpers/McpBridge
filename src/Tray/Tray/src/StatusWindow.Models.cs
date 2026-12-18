using System.IO;
using System.Windows;
using System.Windows.Controls;
using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.Tray;

/// <summary>The Models tab: chooses the model backend and shows only that backend's section. Global only.</summary>
public partial class StatusWindow
{
    private ModelConfigModel? _modelModel;
    private bool _loadingModels;

    private void InitializeModelsTab()
    {
        ModelsTab.Header = Strings.Get("TabModels");
        ModelsBackendLabel.Text = Strings.Get("ModelsBackendLabel");
        ModelsScopeNote.Text = Strings.Get("ModelsGlobalNote");
        ModelsSimpleDescription.Text = Strings.Get("ModelsSimpleDescription");
        ModelsStrategyLabel.Text = Strings.Get("ModelsStrategyLabel");
        ModelsEndpointsLabel.Text = Strings.Get("ModelsEndpointsLabel");

        _modelModel = new ModelConfigModel(SettingsLocations.Global());
        _loadingModels = true;
        try
        {
            ModelsBackendBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ModelBackendSimpleModelServer"), Tag = ModelBackends.SimpleModelServer });
            ModelsBackendBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ModelBackendOllama"), Tag = ModelBackends.Ollama });
            ModelsBackendBox.SelectedItem = ModelsBackendBox.Items.Cast<ComboBoxItem>().First(item => (string)item.Tag! == _modelModel.Backend);

            ModelsStrategyBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ModelsStrategyFailover"), Tag = ModelStrategies.Failover });
            ModelsStrategyBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ModelsStrategyRoundRobin"), Tag = ModelStrategies.RoundRobin });
            ModelsStrategyBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ModelsStrategyExplicit"), Tag = ModelStrategies.Explicit });
            ModelsStrategyBox.SelectedItem = ModelsStrategyBox.Items.Cast<ComboBoxItem>().First(item => (string)item.Tag! == _modelModel.Strategy);

            ShowEndpoints(_modelModel.Endpoints);
        }
        finally
        {
            _loadingModels = false;
        }

        ModelsBackendBox.SelectionChanged += (_, _) =>
        {
            if (!_loadingModels && ModelsBackendBox.SelectedItem is ComboBoxItem { Tag: string backend })
            {
                ApplyModelSetting(() => _modelModel!.SetBackend(backend));
            }
        };
        ModelsStrategyBox.SelectionChanged += (_, _) =>
        {
            if (!_loadingModels && ModelsStrategyBox.SelectedItem is ComboBoxItem { Tag: string strategy })
            {
                ApplyModelSetting(() => _modelModel!.SetStrategy(strategy));
            }
        };

        ShowBackendSection(_modelModel.Backend);
        InitializeSmsSettings();
    }

    private void ShowEndpoints(IReadOnlyList<OllamaEndpointSetting> endpoints)
    {
        ModelsEndpointsList.Items.Clear();
        if (endpoints.Count == 0)
        {
            ModelsEndpointsList.Items.Add(Strings.Get("ModelsNoEndpoints"));
            return;
        }

        foreach (var endpoint in endpoints)
        {
            ModelsEndpointsList.Items.Add($"{endpoint.Name}  {endpoint.Url}{(endpoint.Primary ? "  (primary)" : string.Empty)}");
        }
    }

    /// <summary>Shows the section for the chosen backend and hides the other one.</summary>
    private void ShowBackendSection(string backend)
    {
        SimpleModelServerPanel.Visibility = backend == ModelBackends.SimpleModelServer ? Visibility.Visible : Visibility.Collapsed;
        OllamaPanel.Visibility = backend == ModelBackends.Ollama ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyModelSetting(Action write)
    {
        try
        {
            write();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(Strings.Format("SettingsSaveFailed", ex.Message), Strings.Get("AppName"), MessageBoxButton.OK, MessageBoxImage.Error);
        }

        if (_modelModel is not null)
        {
            ShowBackendSection(_modelModel.Backend);
        }
    }
}
