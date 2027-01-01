using System.Windows;
using System.Windows.Controls;
using AiDevHelpers.Helpers.ModelServerHelper;
using NumberBox = Wpf.Ui.Controls.NumberBox;

namespace AiDevHelpers.Tray;

/// <summary>The SimpleModelServer settings on the Models tab: reads the router's admin config, edits it, saves, and reloads.</summary>
public partial class StatusWindow
{
    private readonly SmsAdminClient _smsAdminClient = new(new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(10) });
    private readonly Dictionary<string, Control> _smsBoxes = [];
    private readonly Dictionary<string, Control> _smsExtraBoxes = [];
    private readonly List<UIElement> _smsExtraElements = [];
    private int _smsStaticRowCount;
    private SmsGlobalSettings? _smsLoaded;

    private void InitializeSmsSettings()
    {
        SmsSaveButton.Content = Strings.Get("SmsSave");
        SmsRefreshButton.Content = Strings.Get("SmsRefresh");
        SmsReloadButton.Content = Strings.Get("SmsReload");

        SmsSettingsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        SmsSettingsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int row = 0; row < SmsAdminParser.EditableSettings.Count; row++)
        {
            string setting = SmsAdminParser.EditableSettings[row];
            SmsSettingsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var label = new TextBlock { Text = Strings.Get($"SmsSetting_{setting}"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) };
            Control box = CreateSmsControl(setting);
            Grid.SetRow(label, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            SmsSettingsGrid.Children.Add(label);
            SmsSettingsGrid.Children.Add(box);
            _smsBoxes[setting] = box;
        }

        _smsStaticRowCount = SmsSettingsGrid.RowDefinitions.Count;
        SmsSaveButton.Click += async (_, _) => await SaveSmsSettingsAsync();
        SmsRefreshButton.Click += async (_, _) => await RefreshSmsSettingsAsync();
        SmsReloadButton.Click += async (_, _) => await ReloadSmsAsync();
        _ = RefreshSmsSettingsAsync();
    }

    /// <summary>Reads the router's config into the fields. When the router does not answer, the fields are disabled.</summary>
    private async Task RefreshSmsSettingsAsync()
    {
        Uri router = ModelServerAddress.Resolve();
        string? json = await _smsAdminClient.GetConfigAsync(router, CancellationToken.None).ConfigureAwait(true);
        SmsGlobalSettings? settings = json is null ? null : SmsAdminParser.ParseConfig(json);
        _smsLoaded = settings;

        bool reachable = settings is not null;
        foreach (Control box in _smsBoxes.Values.Concat(_smsExtraBoxes.Values))
        {
            box.IsEnabled = reachable;
        }

        SmsSaveButton.IsEnabled = reachable;
        SmsReloadButton.IsEnabled = reachable;
        if (settings is null)
        {
            ModelsSmsStatusText.Text = Strings.Format("SmsStatusUnreachable", router.ToString());
            SmsProfilesText.Text = string.Empty;
            return;
        }

        SetSmsAgents(SmsAdminParser.AgentNames(json ?? string.Empty));
        foreach (string setting in SmsAdminParser.EditableSettings)
        {
            SetSmsValue(_smsBoxes[setting], SmsAdminParser.ValueOf(settings, setting));
        }

        BuildSmsExtraRows(settings.Extra);
        foreach ((string path, string value) in settings.Extra)
        {
            SetSmsValue(_smsExtraBoxes[path], value);
        }

        ModelsSmsStatusText.Text = Strings.Format("SmsStatusReachable", router.ToString());
        string profiles = string.Join(", ", settings.Profiles.Select(p => $"{p.Id} {p.Nickname}{(p.IsDefault ? " (default)" : string.Empty)}"));
        SmsProfilesText.Text = Strings.Format("SmsProfilesText", profiles);
    }

    /// <summary>Posts each changed field to the router. Stops at the first refusal and shows its message.</summary>
    private async Task SaveSmsSettingsAsync()
    {
        if (_smsLoaded is null)
        {
            return;
        }

        var changes = SmsAdminParser.Changed(_smsLoaded, ReadSmsBoxes(_smsLoaded));
        if (changes.Count == 0)
        {
            SmsMessageText.Text = Strings.Get("SmsNothingToSave");
            return;
        }

        Uri router = ModelServerAddress.Resolve();
        int saved = 0;
        bool restart = false;
        foreach ((string setting, string value) in changes)
        {
            SmsUpdateResult result = await _smsAdminClient.PostSettingAsync(router, setting, value, CancellationToken.None).ConfigureAwait(true);
            if (!result.Ok)
            {
                SmsMessageText.Text = Strings.Format("SmsSaveFailed", setting, result.Message);
                await RefreshSmsSettingsAsync();
                return;
            }

            saved++;
            restart |= result.RequiresRestart;
        }

        SmsMessageText.Text = Strings.Format("SmsSaved", saved.ToString()) + (restart ? " " + Strings.Get("SmsSaveRestart") : string.Empty);
        await RefreshSmsSettingsAsync();
    }

    private async Task ReloadSmsAsync()
    {
        bool ok = await _smsAdminClient.ReloadAsync(ModelServerAddress.Resolve(), CancellationToken.None).ConfigureAwait(true);
        SmsMessageText.Text = Strings.Get(ok ? "SmsReloaded" : "SmsReloadFailed");
        await RefreshSmsSettingsAsync();
    }

    private SmsGlobalSettings ReadSmsBoxes(SmsGlobalSettings loaded) => loaded with
    {
        RouterHost = SmsText(_smsBoxes["routerHost"]),
        RouterPort = SmsText(_smsBoxes["routerPort"]),
        RouterModelName = SmsText(_smsBoxes["routerModelName"]),
        MainModel = SmsText(_smsBoxes["mainModel"]),
        DraftModel = SmsText(_smsBoxes["draftModel"]),
        EmbedModel = SmsText(_smsBoxes["embedModel"]),
        ConfigurationId = SmsText(_smsBoxes["configurationId"]),
        ContextSize = SmsText(_smsBoxes["contextSize"]),
        GpuLayers = SmsText(_smsBoxes["gpuLayers"]),
        CpuThreads = SmsText(_smsBoxes["cpuThreads"]),
        DraftMode = SmsText(_smsBoxes["draftMode"]),
        DefaultAgentType = SmsText(_smsBoxes["defaultAgentType"]),
        Extra = _smsExtraBoxes.ToDictionary(pair => pair.Key, pair => SmsText(pair.Value), StringComparer.Ordinal),
    };

    /// <summary>
    /// One row per extra setting (ollamaPort, trustedNetworks, agent prompts, model fields), rebuilt after each read
    /// because the model roles come from the router. The fixed rows above them are kept.
    /// </summary>
    private void BuildSmsExtraRows(IReadOnlyDictionary<string, string> extra)
    {
        foreach (UIElement element in _smsExtraElements)
        {
            SmsSettingsGrid.Children.Remove(element);
        }

        _smsExtraElements.Clear();
        _smsExtraBoxes.Clear();
        while (SmsSettingsGrid.RowDefinitions.Count > _smsStaticRowCount)
        {
            SmsSettingsGrid.RowDefinitions.RemoveAt(SmsSettingsGrid.RowDefinitions.Count - 1);
        }

        int row = _smsStaticRowCount;
        foreach (string path in extra.Keys)
        {
            SmsSettingsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = path, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) };
            Control box = CreateSmsControl(path);
            Grid.SetRow(label, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            SmsSettingsGrid.Children.Add(label);
            SmsSettingsGrid.Children.Add(box);
            _smsExtraBoxes[path] = box;
            _smsExtraElements.Add(label);
            _smsExtraElements.Add(box);
            row++;
        }
    }

    /// <summary>
    /// One control per setting path: numbers get a NumberBox, fixed choices a ComboBox, lists and prompts a multi-line
    /// TextBox, the rest a TextBox.
    /// </summary>
    private static Control CreateSmsControl(string setting)
    {
        Control control = setting switch
        {
            "routerPort" or "ollamaPort" => new NumberBox { Minimum = 1, Maximum = 65535 },
            "configurationId" => new NumberBox { Minimum = 1 },
            "contextSize" => new NumberBox { Minimum = 1 },
            "gpuLayers" or "cpuThreads" => new ComboBox { IsEditable = true, ItemsSource = new[] { "auto" } },
            "draftMode" => new ComboBox { IsEditable = true, ItemsSource = SmsAdminParser.DraftModes },
            "defaultAgentType" => new ComboBox(),
            "trustedNetworks" => MultiLine(),
            _ when setting.EndsWith(".num_ctx", StringComparison.Ordinal) => new NumberBox { Minimum = 1 },
            _ when setting.EndsWith(".num_gpu", StringComparison.Ordinal) => new NumberBox { Minimum = 0 },
            _ when setting.EndsWith(".stop", StringComparison.Ordinal) || setting.EndsWith(".systemPrompt", StringComparison.Ordinal) => MultiLine(),
            _ => new TextBox(),
        };
        control.Margin = new Thickness(0, 2, 0, 2);
        control.MaxWidth = 320;
        control.HorizontalAlignment = HorizontalAlignment.Left;
        return control;
    }

    private static TextBox MultiLine() => new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };

    /// <summary>Fills the default-agent list with the router's agent types, keeping the current choice selectable.</summary>
    private void SetSmsAgents(IReadOnlyList<string> names)
    {
        if (_smsBoxes["defaultAgentType"] is not ComboBox combo)
        {
            return;
        }

        string current = SmsText(combo);
        combo.Items.Clear();
        foreach (string name in names)
        {
            combo.Items.Add(name);
        }

        SetSmsValue(combo, current);
    }

    private static void SetSmsValue(Control control, string value)
    {
        switch (control)
        {
            case ComboBox { IsEditable: false } choice:
                if (!choice.Items.Contains(value))
                {
                    choice.Items.Add(value);
                }

                choice.SelectedItem = value;
                break;
            case ComboBox editable:
                editable.Text = value;
                break;
            case NumberBox number:
                number.Value = SmsAdminParser.NumberFor(value);
                break;
            case TextBox text:
                text.Text = value;
                break;
        }
    }

    private static string SmsText(Control control) => control switch
    {
        ComboBox { IsEditable: false } choice => (choice.SelectedItem as string ?? string.Empty).Trim(),
        ComboBox editable => (editable.Text ?? string.Empty).Trim(),
        NumberBox number => (number.Text ?? string.Empty).Trim(),
        TextBox text => text.Text.Trim(),
        _ => string.Empty,
    };
}
