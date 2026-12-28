using System.Windows;
using System.Windows.Controls;

namespace AiDevHelpers.Tray;

/// <summary>The Status page. Closing it hides it, so the tray keeps running and the page opens again from the icon.</summary>
public partial class StatusWindow : Window
{
    /// <summary>The person asked to close the instance on this row. The tray decides, asks, and runs it.</summary>
    public event Action<InstanceRow>? CloseRequested;

    /// <summary>The person asked to revoke this client. The tray confirms, revokes and refreshes the list.</summary>
    public event Action<ClientRow>? RevokeClientRequested;

    /// <summary>The person asked to revoke every listed client. The tray confirms, revokes each one and refreshes the list.</summary>
    public event Action? RevokeAllClientsRequested;


    /// <summary>The person changed the start setting in the window.</summary>
    public event Action<StartupMode>? StartupChanged;


    private bool _allowClose;

    /// <summary>What the window does at start and when minimized. Set by the tray from the saved settings and by the combo box.</summary>
    public StartupMode Mode { get; private set; } = StartupMode.Open;

    /// <summary>Raised when the user picks a global Visual Studio edition: "Normal" or "Insiders".</summary>
    public event Action<string>? EditionChanged;

    /// <summary>Selects the global edition without raising <see cref="EditionChanged"/>.</summary>
    public void SetEdition(string edition)
    {
        foreach (ComboBoxItem item in EditionBox.Items)
        {
            if (item.Tag is string value && string.Equals(value, edition, StringComparison.OrdinalIgnoreCase))
            {
                EditionBox.SelectedItem = item;
            }
        }
    }

    /// <summary>Selects the start setting without raising <see cref="StartupChanged"/>.</summary>
    public void SetMode(StartupMode mode)
    {
        Mode = mode;
        foreach (ComboBoxItem item in StartupBox.Items)
        {
            if (item.Tag is StartupMode m && m == mode)
            {
                StartupBox.SelectedItem = item;
            }
        }
    }

    /// <summary>Lets the window close for real when the tray exits; closing it otherwise only hides it.</summary>
    public void AllowClose() => _allowClose = true;

    private void RefreshServiceButtons()
    {
        StartButton.IsEnabled = _services.CanRun(ServiceAction.Start);
        StopButton.IsEnabled = _services.CanRun(ServiceAction.Stop);
        RestartButton.IsEnabled = _services.CanRun(ServiceAction.Restart);
        StartModeBox.IsEnabled = _services.CanRun(ServiceAction.StartupAutomatic) || _services.CanRun(ServiceAction.StartupManual) || _services.CanRun(ServiceAction.StartupDisabled);
        InstallButton.IsEnabled = _services.CanRun(ServiceAction.Install);
        UninstallButton.IsEnabled = _services.CanRun(ServiceAction.Uninstall);
        ReinstallButton.IsEnabled = _services.CanRun(ServiceAction.Reinstall);
        ExtensionVsButton.IsEnabled = _services.CanInstallExtension;
        ExtensionVsReinstallButton.IsEnabled = _services.CanInstallExtension;
        ExtensionVsRepairButton.IsEnabled = _services.CanInstallExtension;
        ExtensionCodeButton.IsEnabled = _services.CanInstallExtension;
        ExtensionCodeReinstallButton.IsEnabled = _services.CanInstallExtension;
        ExtensionCodeRepairButton.IsEnabled = _services.CanInstallExtension;
        RefreshSimpleModelServer();
    }

    private void ServiceStart_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Start);

    private void ServiceStop_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Stop);

    private void ServiceRestart_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Restart);

    private void BrokerStart_Click(object sender, RoutedEventArgs e) => _ = _services.StartBrokerAsync();

    private void BrokerStop_Click(object sender, RoutedEventArgs e) => _ = _services.StopBrokerAsync();

    private void BrokerRestart_Click(object sender, RoutedEventArgs e) => _ = _services.RestartBrokerAsync();

    // The tray-at-logon checkbox writes the user's own value at once; the box is then set from what was stored.
    private void TrayAtLogon_Click(object sender, RoutedEventArgs e)
    {
        var box = (System.Windows.Controls.CheckBox)sender;
        _services.SetTrayAtLogon(box.IsChecked == true);
        // SetCurrentValue keeps the one-way binding to TrayAtLogonChecked, so later refreshes still reach the box.
        box.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, _services.TrayAtLogonChecked);
    }

    // The elevation-at-logon checkbox runs the elevated writer; the box then shows what is stored, so a declined prompt leaves it unchanged.
    private async void BrokerAtLogon_Click(object sender, RoutedEventArgs e)
    {
        var box = (System.Windows.Controls.CheckBox)sender;
        await _services.SetBrokerAtLogonAsync(box.IsChecked == true);
        box.IsChecked = _services.BrokerAtLogonChecked;
    }

    /// <summary>The start-mode dropdown: choosing a mode applies it to the service.</summary>
    private bool _startModeLoading;

    /// <summary>Shows the service's actual start setting in the dropdown. Changing the selection is not triggered by this.</summary>
    private void SyncStartMode()
    {
        var type = _services.StartType;
        if (type is null)
        {
            return;
        }

        _startModeLoading = true;
        StartModeBox.SelectedIndex = type switch
        {
            ServiceStartType.Automatic => 0,
            ServiceStartType.Manual => 1,
            _ => 2,
        };
        _startModeLoading = false;
    }

    private void StartMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_startModeLoading)
        {
            return;
        }

        if (StartModeBox.SelectedItem is ComboBoxItem { Tag: ServiceAction action })
        {
            _ = _services.RunAsync(action);
        }
    }

    private void ServiceInstall_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Install);

    private void ServiceUninstall_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Uninstall);

    private void ServiceReinstall_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Reinstall);

    private void ExtensionVs_Click(object sender, RoutedEventArgs e) => _ = _services.InstallExtensionAsync(ExtensionTarget.VisualStudio);

    // The install script removes the current extension before installing, so Reinstall and Repair run the same script for now.
    private void ExtensionVsReinstall_Click(object sender, RoutedEventArgs e) => _ = _services.InstallExtensionAsync(ExtensionTarget.VisualStudio, ExtensionMode.Reinstall);

    private void ExtensionVsRepair_Click(object sender, RoutedEventArgs e) => _ = _services.InstallExtensionAsync(ExtensionTarget.VisualStudio, ExtensionMode.Repair);

    private void ExtensionCode_Click(object sender, RoutedEventArgs e) => _ = _services.InstallExtensionAsync(ExtensionTarget.VsCode);

    private void ExtensionCodeReinstall_Click(object sender, RoutedEventArgs e) => _ = _services.InstallExtensionAsync(ExtensionTarget.VsCode, ExtensionMode.Reinstall);

    private void ExtensionCodeRepair_Click(object sender, RoutedEventArgs e) => _ = _services.InstallExtensionAsync(ExtensionTarget.VsCode, ExtensionMode.Repair);

    private void CloseRow_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is InstanceRow row)
        {
            CloseRequested?.Invoke(row);
        }
    }


    private void ClientsRevokeAll_Click(object sender, RoutedEventArgs e) => RevokeAllClientsRequested?.Invoke();

    private void ClientRevoke_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ClientRow row)
        {
            RevokeClientRequested?.Invoke(row);
        }
    }

    private readonly ServicesViewModel _services;

    public StatusWindow(StatusViewModel status, InstancesViewModel instances, ServicesViewModel services, ClientsViewModel clients, IndexerViewModel indexer, LogsViewModel logs, PolicyViewModel policy, AlwaysAllowViewModel allowed, AboutInfo about, Func<string> diagnostics, Func<IReadOnlyList<string>> recentRepos)
    {
        _recentRepos = recentRepos;
        InitializeComponent();
        DataContext = status;
        Title = Strings.Get("AppName");

        StatusTab.Header = Strings.Get("TabStatus");
        InstancesTab.Header = Strings.Get("TabInstances");
        ServicesTab.Header = Strings.Get("TabServices");
        _services = services;
        ServicesPanel.DataContext = services;
        StartButton.Content = Strings.Get("ServiceStart");
        StopButton.Content = Strings.Get("ServiceStop");
        RestartButton.Content = Strings.Get("ServiceRestart");
        StartModeBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ServiceStartAutomatic"), Tag = ServiceAction.StartupAutomatic });
        StartModeBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ServiceStartManual"), Tag = ServiceAction.StartupManual });
        StartModeBox.Items.Add(new ComboBoxItem { Content = Strings.Get("ServiceStartDisabled"), Tag = ServiceAction.StartupDisabled });
        SyncStartMode();
        ExtensionsSectionLabel.Text = Strings.Get("ExtensionsSection");
        RepairServicesTitle.Text = Strings.Get("RepairSection");
        TrayServiceGroup.Header = Strings.Get("TrayServiceSection");
        InstallButton.Content = Strings.Get("ServiceInstall");
        UninstallButton.Content = Strings.Get("ServiceUninstall");
        ReinstallButton.Content = Strings.Get("ServiceReinstall");
        ExtensionVsButton.Content = Strings.Get("ExtensionVsButton");
        ExtensionCodeButton.Content = Strings.Get("ExtensionCodeButton");
        ExtensionVsReinstallButton.Content = Strings.Get("ExtensionReinstallButton");
        ExtensionVsRepairButton.Content = Strings.Get("ExtensionRepairButton");
        ExtensionCodeReinstallButton.Content = Strings.Get("ExtensionReinstallButton");
        ExtensionCodeRepairButton.Content = Strings.Get("ExtensionRepairButton");
        VsExtensionTitle.Text = Strings.Get("VsExtensionTitle");
        CodeExtensionTitle.Text = Strings.Get("CodeExtensionTitle");
        services.PropertyChanged += (_, _) =>
        {
            RefreshServiceButtons();
            SyncStartMode();
        };
        RefreshServiceButtons();
        IdeColumn.Header = Strings.Get("ColIde");
        RepoColumn.Header = Strings.Get("ColRepo");
        BranchColumn.Header = Strings.Get("ColBranch");
        PathColumn.Header = Strings.Get("ColPath");
        OpenFileColumn.Header = Strings.Get("ColOpenFile");
        StartedColumn.Header = Strings.Get("ColStarted");
        PidColumn.Header = Strings.Get("ColPid");
        UserColumn.Header = Strings.Get("ColUser");
        ActionColumn.Header = Strings.Get("ColAction");
        EmptyText.Text = Strings.Get("EmptyInstances");

        InstancesGrid.ItemsSource = instances.Rows;
        void ShowEmptyText() => EmptyText.Visibility = instances.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        ShowEmptyText();
        instances.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InstancesViewModel.IsEmpty))
            {
                ShowEmptyText();
            }
        };

        StartupLabel.Text = Strings.Get("StartupLabel");
        StartupBox.Items.Add(new ComboBoxItem { Content = Strings.Get("StartOpen"), Tag = StartupMode.Open });
        StartupBox.Items.Add(new ComboBoxItem { Content = Strings.Get("StartMinimized"), Tag = StartupMode.Minimized });
        StartupBox.Items.Add(new ComboBoxItem { Content = Strings.Get("StartTray"), Tag = StartupMode.Tray });
        StartupBox.Items.Add(new ComboBoxItem { Content = Strings.Get("StartSignIn"), Tag = StartupMode.SignIn });
        StartupBox.SelectionChanged += (_, _) =>
        {
            if (StartupBox.SelectedItem is ComboBoxItem { Tag: StartupMode mode })
            {
                Mode = mode;
                StartupChanged?.Invoke(mode);
            }
        };

        EditionLabel.Text = Strings.Get("EditionLabel");
        EditionBox.Items.Add(new ComboBoxItem { Content = Strings.Get("EditionNormal"), Tag = "Normal" });
        EditionBox.Items.Add(new ComboBoxItem { Content = Strings.Get("EditionInsiders"), Tag = "Insiders" });
        EditionBox.SelectionChanged += (_, _) =>
        {
            if (EditionBox.SelectedItem is ComboBoxItem { Tag: string edition })
            {
                EditionChanged?.Invoke(edition);
            }
        };

        ClientsGrid.ItemsSource = clients.Rows;
        ClientsMessage.SetBinding(System.Windows.Controls.TextBlock.TextProperty,
            new System.Windows.Data.Binding(nameof(ClientsViewModel.Message)) { Source = clients });
        ClientsTab.Header = Strings.Get("ClientsTab");
        ClientsRevokeAllButton.Content = Strings.Get("ClientsRevokeAll");
        ClientsNameColumn.Header = Strings.Get("ClientsColName");
        ClientsRegisteredColumn.Header = Strings.Get("ClientsColRegistered");
        ClientsLastUsedColumn.Header = Strings.Get("ClientsColLastUsed");
        ClientsRevokeColumn.Header = Strings.Get("ClientsColRevoke");

        InitializeIndexerTab(indexer);
        InitializeConfigForm();
        InitializeLogsTab(logs);
        InitializePolicyTab(policy);
        InitializeAllowedTab(allowed);
        InitializeAboutTab(about, diagnostics);
        InitializeModelsTab();
        InitializeSimpleModelServer();
        InitializeSettingsTab();

        // In tray mode, minimizing hides the window to the tray instead of the taskbar.
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && DropdownRules.IsHiddenOnMinimize(Mode))
            {
                WindowState = WindowState.Normal;
                Hide();
            }
        };

        Closing += (_, e) =>
        {
            if (_allowClose)
            {
                return;
            }

            e.Cancel = true;
            Hide();
        };
    }
}

