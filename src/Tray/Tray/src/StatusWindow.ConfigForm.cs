using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.Tray;

/// <summary>The global settings form on the Config tab: a checkbox per toggle, the backend and strategy, and the code_work model types.</summary>
public partial class StatusWindow
{
    private readonly Dictionary<string, CheckBox> _configToggles = new(StringComparer.Ordinal);
    private ComboBox? _configBackend;
    private ComboBox? _configStrategy;
    private TextBox? _configDraftModel;
    private TextBox? _configDifficultModel;
    private TextBox? _configPlanOrchestratorModel;
    private ComboBox? _configMaxUnits;
    private TextBox? _configReviewPrompt;
    private TextBox? _configRequestTemplate;
    private TextBox? _configImplementationPrompt;
    private TextBox? _configImplementationReviewPrompt;
    private ComboBox? _configRecheckLimit;
    private TextBlock? _configFormStatus;
    private GlobalSettingsForm? _globalForm;

    private void InitializeConfigForm()
    {
        ConfigTab.Header = Strings.Get("TabConfig");
        ConfigSecretsNote.Text = Strings.Get("ConfigSecretsNote");
        _globalForm = new GlobalSettingsForm(SettingsLocations.Global());
        ConfigFormGroup.Header = Strings.Get("ConfigFormTitle");
        ConfigFormPanel.Children.Clear();
        _configToggles.Clear();

        foreach (var key in SettingKeys.Defaults.Keys.OrderBy(key => key, StringComparer.Ordinal))
        {
            var box = new CheckBox { Content = Strings.Get(SettingsTabModel.LabelResource(key)), Margin = new Thickness(0, 2, 0, 2) };
            _configToggles[key] = box;
            ConfigFormPanel.Children.Add(box);
        }

        _configBackend = ChoiceBox(Strings.Get("ModelsBackendLabel"),
            (ModelBackends.SimpleModelServer, Strings.Get("ModelBackendSimpleModelServer")),
            (ModelBackends.Ollama, Strings.Get("ModelBackendOllama")));
        _configStrategy = ChoiceBox(Strings.Get("ModelsStrategyLabel"),
            (ModelStrategies.Failover, Strings.Get("ModelsStrategyFailover")),
            (ModelStrategies.RoundRobin, Strings.Get("ModelsStrategyRoundRobin")),
            (ModelStrategies.Explicit, Strings.Get("ModelsStrategyExplicit")));
        _configDraftModel = TextField(Strings.Get("ConfigFormDraftModelType"));
        _configDifficultModel = TextField(Strings.Get("ConfigFormDifficultModelType"));
        _configPlanOrchestratorModel = TextField(Strings.Get("ConfigFormPlanOrchestratorModelType"));
        _configMaxUnits = ChoiceBox(Strings.Get("ConfigFormMaxConcurrentUnits"),
            Enumerable.Range(PlanConcurrency.Min, PlanConcurrency.Max - PlanConcurrency.Min + 1)
                .Select(number => (number.ToString(CultureInfo.InvariantCulture), number.ToString(CultureInfo.InvariantCulture)))
                .ToArray());
        _configReviewPrompt = TextArea(Strings.Get("ConfigFormReviewPrompt"));
        _configRequestTemplate = TextArea(Strings.Get("ConfigFormRequestTemplate"));
        _configImplementationPrompt = TextArea(Strings.Get("ConfigFormImplementationPrompt"));
        _configImplementationReviewPrompt = TextArea(Strings.Get("ConfigFormImplementationReviewPrompt"));
        _configRecheckLimit = ChoiceBox(Strings.Get("ConfigFormRecheckLimit"),
            Enumerable.Range(PlanRechecks.Min, PlanRechecks.Max - PlanRechecks.Min + 1)
                .Select(number => (number.ToString(CultureInfo.InvariantCulture), number.ToString(CultureInfo.InvariantCulture)))
                .ToArray());

        var save = new Button { Content = Strings.Get("ConfigFormSave"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(12, 2, 12, 2) };
        save.Click += (_, _) => SaveConfigForm();
        ConfigFormPanel.Children.Add(save);

        _configFormStatus = new TextBlock { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        ConfigFormPanel.Children.Add(_configFormStatus);

        LoadConfigForm();
    }

    private void LoadConfigForm()
    {
        if (_globalForm is null)
        {
            return;
        }

        var draft = _globalForm.Load();
        foreach (var (key, box) in _configToggles)
        {
            box.IsChecked = draft.Toggles[key];
        }

        SelectChoice(_configBackend!, draft.Backend);
        SelectChoice(_configStrategy!, draft.Strategy);
        _configDraftModel!.Text = draft.DraftModelType;
        _configDifficultModel!.Text = draft.DifficultModelType;
        _configPlanOrchestratorModel!.Text = draft.PlanOrchestratorModelType;
        SelectChoice(_configMaxUnits!, draft.MaxConcurrentUnits.ToString(CultureInfo.InvariantCulture));
        _configReviewPrompt!.Text = draft.ReviewPrompt;
        _configRequestTemplate!.Text = draft.RequestTemplate;
        _configImplementationPrompt!.Text = draft.ImplementationPrompt;
        _configImplementationReviewPrompt!.Text = draft.ImplementationReviewPrompt;
        SelectChoice(_configRecheckLimit!, draft.RecheckLimit.ToString(CultureInfo.InvariantCulture));
    }

    private void SaveConfigForm()
    {
        if (_globalForm is null)
        {
            return;
        }

        var toggles = _configToggles.ToDictionary(pair => pair.Key, pair => pair.Value.IsChecked == true, StringComparer.Ordinal);
        var draft = new GlobalSettingsDraft(
            toggles,
            ChoiceValue(_configBackend!),
            ChoiceValue(_configStrategy!),
            _configDraftModel!.Text,
            _configDifficultModel!.Text,
            _configPlanOrchestratorModel!.Text,
            int.Parse(ChoiceValue(_configMaxUnits!), CultureInfo.InvariantCulture),
            _configReviewPrompt!.Text,
            _configRequestTemplate!.Text,
            _configImplementationPrompt!.Text,
            _configImplementationReviewPrompt!.Text,
            int.Parse(ChoiceValue(_configRecheckLimit!), CultureInfo.InvariantCulture));

        try
        {
            _globalForm.Save(draft);
            _configFormStatus!.Text = Strings.Get("ConfigFormSaved");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _configFormStatus!.Text = Strings.Format("ConfigFormFailed", ex.Message);
        }
    }

    private void AddRow(string label, UIElement control)
    {
        ConfigFormPanel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 0) });
        ConfigFormPanel.Children.Add(control);
    }

    private ComboBox ChoiceBox(string label, params (string Value, string Text)[] choices)
    {
        var box = new ComboBox { Margin = new Thickness(0, 2, 0, 0), MinWidth = 240, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (value, text) in choices)
        {
            box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        }

        AddRow(label, box);
        return box;
    }

    private TextBox TextField(string label)
    {
        var box = new TextBox { Margin = new Thickness(0, 2, 0, 0), MinWidth = 240, HorizontalAlignment = HorizontalAlignment.Left };
        AddRow(label, box);
        return box;
    }

    // A multiline box that wraps, with spell check on; WPF has spelling only, no grammar check.
    private TextBox TextArea(string label)
    {
        var box = new TextBox
        {
            Margin = new Thickness(0, 2, 0, 0),
            MinWidth = 360,
            MinHeight = 96,
            HorizontalAlignment = HorizontalAlignment.Left,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        SpellCheck.SetIsEnabled(box, true);
        AddRow(label, box);
        return box;
    }

    private static void SelectChoice(ComboBox box, string value)
    {
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(item => (string)item.Tag! == value);
    }

    private static string ChoiceValue(ComboBox box) => (string)((ComboBoxItem)box.SelectedItem).Tag!;
}
