using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AiDevHelpers.Common;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.Plugins;
using AiDevHelpers.Plugins.Loader;
using AiDevHelpers.Plugins.Settings;

namespace AiDevHelpers.Tray;

/// <summary>The Plugins tab: each plugin's settings, buttons and policy rows, at the global level or for a repo.</summary>
public partial class StatusWindow
{
    private string _pluginsMessage = string.Empty;

    private void InitializePluginsTab()
    {
        PluginsTab.Header = Strings.Get("TabPlugins");
        PluginsRepoBox.ToolTip = Strings.Get("PluginsRepoLabel");
        AutomationProperties.SetName(PluginsRepoBox, Strings.Get("PluginsRepoLabel"));
        PluginsRepoBox.DropDownOpened += (_, _) => PluginsRepoBox.ItemsSource = _recentRepos();
        PluginsRepoBox.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(ReloadPlugins);
        PluginsRepoBox.LostFocus += (_, _) => ReloadPlugins();
        PluginsTab.GotFocus += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, PluginsTab))
            {
                ReloadPlugins();
            }
        };
        ReloadPlugins();
    }

    private PluginsTabModel CreatePluginsModel()
    {
        var repo = PluginsRepoBox.Text.Trim();
        var store = new PluginSettingsStore(
            System.IO.Path.Combine(PluginStore.DefaultFolder, PluginSettingsStore.GlobalFileName), PluginHosting.SettingsAuditPath);
        var policy = new ToolPolicyStore(ToolPolicyStore.DefaultPath);
        return new PluginsTabModel(
            SettingsSchema.DefaultPath, store, PluginFolderGuard.IsAdminOnlyFile, () => policy.Current().Modes,
            repo.Length == 0 ? null : repo, PluginActionClient.RunElevatedAsync);
    }

    private void ReloadPlugins()
    {
        var model = CreatePluginsModel();
        PluginsPanel.Children.Clear();
        if (_pluginsMessage.Length > 0)
        {
            PluginsPanel.Children.Add(Text(_pluginsMessage, FontWeights.SemiBold));
        }

        var plugins = model.Plugins();
        if (plugins.Count == 0)
        {
            PluginsPanel.Children.Add(Text(Strings.Get("PluginsNone")));
            return;
        }

        foreach (var owner in plugins)
        {
            var body = new StackPanel { Margin = new Thickness(8) };
            BuildPluginBody(model, owner, body);
            var header = owner.State == "loaded" ? owner.Name : Strings.Format("PluginsNotRunning", owner.Name, owner.State);
            PluginsPanel.Children.Add(new GroupBox { Header = header, Content = body, Margin = new Thickness(0, 0, 0, 8) });
        }
    }

    private void BuildPluginBody(PluginsTabModel model, SettingsOwner owner, StackPanel body)
    {
        var rows = model.Rows(owner).ToDictionary(r => r.Descriptor.Key);
        foreach (var page in owner.Pages.OrderBy(p => p.Order))
        {
            body.Children.Add(Text(page.Title, FontWeights.Bold));
            foreach (var section in page.Sections.OrderBy(s => s.Order))
            {
                body.Children.Add(Text(section.Title, FontWeights.SemiBold));
                foreach (var key in section.Settings)
                {
                    if (rows.Remove(key, out var placed))
                    {
                        body.Children.Add(BuildPluginRow(model, owner, placed));
                    }
                }
            }
        }

        foreach (var row in rows.Values.OrderBy(r => r.Descriptor.Order))
        {
            body.Children.Add(BuildPluginRow(model, owner, row));
        }

        foreach (var policy in model.PolicyRows(owner))
        {
            body.Children.Add(BuildPluginPolicyRow(policy));
        }
    }

    private StackPanel BuildPluginRow(PluginsTabModel model, SettingsOwner owner, ResolvedSetting row)
    {
        var setting = row.Descriptor;
        var line = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        line.Children.Add(new TextBlock { Text = setting.Title, ToolTip = setting.Description, Width = 220, VerticalAlignment = VerticalAlignment.Center });
        if (setting.Kind != SettingKind.Button)
        {
            var (editor, value) = BuildEditor(setting, row.Value);
            AutomationProperties.SetName(editor, setting.Title);
            AutomationProperties.SetHelpText(editor, setting.Description);
            line.Children.Add(editor);
            line.Children.Add(Command(Strings.Get("PluginsSave"), setting.Title, () => model.SaveAsync(owner, setting.Key, value())));
            line.Children.Add(Text(Strings.Get(row.State == OverrideState.Custom ? "PluginsCustom" : "PluginsInherited")));
            if (row.State == OverrideState.Custom)
            {
                line.Children.Add(Command(Strings.Get("PluginsReset"), setting.Title, () => model.ResetAsync(owner, setting.Key)));
            }
            else if (model.Repository is not null && row.InheritedValue is { } inherited)
            {
                line.Children.Add(Command(Strings.Get("PluginsCustomize"), setting.Title, () => model.SaveAsync(owner, setting.Key, inherited)));
            }

            if (row.Ignored)
            {
                line.Children.Add(Text(Strings.Get("PluginsIgnored")));
            }
        }

        foreach (var action in setting.Actions.Where(a => a.Kind == SettingActionKind.Invoke))
        {
            var button = Command(action.Title, action.Title, async () =>
            {
                var result = await PluginActionClient.RunAsync(
                    PluginActionWire.PipeNameForCurrentUser(), owner.Id, action.Id, model.Repository, CancellationToken.None);
                _pluginsMessage = result.Message;
                return (result.Success, result.Message);
            });
            button.ToolTip = action.Description;
            button.IsEnabled = model.CanRun(owner);
            line.Children.Add(button);
        }

        if (setting.Reloadable is false)
        {
            line.Children.Add(Text(Strings.Get("PluginsNeedsRestart")));
        }

        return new StackPanel { Children = { line } };
    }

    // The control for a kind, and how to read it back as the stored text.
    private static (FrameworkElement Control, Func<string> Value) BuildEditor(SettingDescriptor setting, string? value)
    {
        if (setting.Kind == SettingKind.Toggle)
        {
            var box = new CheckBox { IsChecked = value == "true", Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            return (box, () => box.IsChecked == true ? "true" : "false");
        }

        if (setting.Kind == SettingKind.Dropdown)
        {
            var list = new ComboBox { Width = 180, Margin = new Thickness(0, 0, 8, 0) };
            foreach (var choice in setting.Choices)
            {
                list.Items.Add(new ComboBoxItem { Content = choice.Title, Tag = choice.Value });
            }

            list.SelectedItem = list.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag! == value);
            return (list, () => (list.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty);
        }

        var text = new TextBox { Text = value ?? string.Empty, Width = 180, Margin = new Thickness(0, 0, 8, 0) };
        return (text, () => text.Text);
    }

    private StackPanel BuildPluginPolicyRow(PluginPolicyRow row)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        line.Children.Add(new TextBlock { Text = row.Item.Title, ToolTip = row.Item.Description, Width = 220, VerticalAlignment = VerticalAlignment.Center });
        var box = new ComboBox { Width = 110, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(box, row.Item.Title);
        foreach (var mode in Enum.GetValues<ToolMode>())
        {
            box.Items.Add(new ComboBoxItem { Content = ModeName(mode), Tag = mode });
        }

        box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(i => (ToolMode)i.Tag! == row.Current);
        box.SelectionChanged += async (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: ToolMode mode })
            {
                var result = await TrayPolicyClient.SetAsync($"{row.Key}={mode.ToString().ToLowerInvariant()}", CancellationToken.None);
                _pluginsMessage = result.Ok ? string.Empty : Strings.Format("SettingsSaveFailed", result.Message);
                ReloadPlugins();
            }
        };
        line.Children.Add(box);
        line.Children.Add(Text(Strings.Format("PluginsPolicyDefault", ModeName(row.Item.DefaultMode))));
        return line;
    }

    private static string ModeName(ToolMode mode) => Strings.Get("PluginsMode" + mode);

    private static TextBlock Text(string text, FontWeight? weight = null) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = weight ?? FontWeights.Normal,
        Margin = new Thickness(0, 2, 8, 2),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private Button Command(string label, string about, Func<Task<(bool Ok, string Message)>> run)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 1, 8, 1) };
        AutomationProperties.SetName(button, label == about ? label : $"{label} {about}");
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            _pluginsMessage = string.Empty;
            var (ok, message) = await run();
            if (!ok)
            {
                _pluginsMessage = Strings.Format("SettingsSaveFailed", message);
            }

            ReloadPlugins();
        };
        return button;
    }
}
