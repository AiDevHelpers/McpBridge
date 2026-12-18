using System.Windows;
using System.Windows.Controls;
using AiDevHelpers.Helpers.ModelServerHelper;

namespace AiDevHelpers.Tray;

/// <summary>The SimpleModelServer settings on the Models tab: reads the router's admin config, edits it, saves, and reloads.</summary>
public partial class StatusWindow
{
    private readonly SmsAdminClient _smsAdminClient = new(new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(10) });
    private readonly Dictionary<string, TextBox> _smsBoxes = [];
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

            var label = new TextBlock { Text = Strings.Get("SmsSetting_" + setting), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) };
            var box = new TextBox { Margin = new Thickness(0, 2, 0, 2), MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
            Grid.SetRow(label, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            SmsSettingsGrid.Children.Add(label);
            SmsSettingsGrid.Children.Add(box);
            _smsBoxes[setting] = box;
        }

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
        foreach (TextBox box in _smsBoxes.Values)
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

        foreach (string setting in SmsAdminParser.EditableSettings)
        {
            _smsBoxes[setting].Text = SmsAdminParser.ValueOf(settings, setting);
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
        RouterHost = _smsBoxes["routerHost"].Text.Trim(),
        RouterPort = _smsBoxes["routerPort"].Text.Trim(),
        RouterModelName = _smsBoxes["routerModelName"].Text.Trim(),
        MainModel = _smsBoxes["mainModel"].Text.Trim(),
        DraftModel = _smsBoxes["draftModel"].Text.Trim(),
        EmbedModel = _smsBoxes["embedModel"].Text.Trim(),
        ConfigurationId = _smsBoxes["configurationId"].Text.Trim(),
        ContextSize = _smsBoxes["contextSize"].Text.Trim(),
        GpuLayers = _smsBoxes["gpuLayers"].Text.Trim(),
        CpuThreads = _smsBoxes["cpuThreads"].Text.Trim(),
        DraftMode = _smsBoxes["draftMode"].Text.Trim(),
        DefaultAgentType = _smsBoxes["defaultAgentType"].Text.Trim(),
    };
}
