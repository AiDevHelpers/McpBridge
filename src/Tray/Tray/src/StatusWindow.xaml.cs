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

    /// <summary>The Clients tab was opened or Refresh was pressed. The tray asks the MCP server for the list.</summary>
    public event Action? RefreshClientsRequested;

    /// <summary>The person changed the start setting in the window.</summary>
    public event Action<StartupMode>? StartupChanged;

    private bool _allowClose;

    /// <summary>What the window does at start and when minimized. Set by the tray from the saved settings and by the combo box.</summary>
    public StartupMode Mode { get; private set; } = StartupMode.Open;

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
        AutoButton.IsEnabled = _services.CanRun(ServiceAction.StartupAutomatic);
        ManualButton.IsEnabled = _services.CanRun(ServiceAction.StartupManual);
        InstallButton.IsEnabled = _services.CanRun(ServiceAction.Install);
        UninstallButton.IsEnabled = _services.CanRun(ServiceAction.Uninstall);
        ExtensionVsButton.IsEnabled = _services.CanInstallExtension;
        ExtensionCodeButton.IsEnabled = _services.CanInstallExtension;
    }

    private void ServiceStart_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Start);

    private void ServiceStop_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Stop);

    private void ServiceRestart_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Restart);

    private void ServiceAuto_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.StartupAutomatic);

    private void ServiceManual_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.StartupManual);

    private void ServiceInstall_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Install);

    private void ServiceUninstall_Click(object sender, RoutedEventArgs e) => _ = _services.RunAsync(ServiceAction.Uninstall);

    private void ExtensionVs_Click(object sender, RoutedEventArgs e) => _ = _services.InstallExtensionAsync(ExtensionTarget.VisualStudio);

    private void ExtensionCode_Click(object sender, RoutedEventArgs e) => _ = _services.InstallExtensionAsync(ExtensionTarget.VsCode);

    private void RunAtLogin_Click(object sender, RoutedEventArgs e) => _services.SetRunAtLogin(RunAtLoginBox.IsChecked == true);

    private void CloseRow_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is InstanceRow row)
        {
            CloseRequested?.Invoke(row);
        }
    }

    /// <summary>Shows the client rows, or a message when there are none or the server cannot be reached.</summary>
    public void SetClients(IReadOnlyList<ClientRow> rows, string? message)
    {
        ClientsGrid.ItemsSource = rows;
        ClientsMessage.Text = message ?? "";
    }

    private void ClientsRefresh_Click(object sender, RoutedEventArgs e) => RefreshClientsRequested?.Invoke();

    private void ClientsRevokeAll_Click(object sender, RoutedEventArgs e) => RevokeAllClientsRequested?.Invoke();

    private void ClientRevoke_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ClientRow row)
        {
            RevokeClientRequested?.Invoke(row);
        }
    }

    private readonly ServicesViewModel _services;

    public StatusWindow(StatusViewModel status, InstancesViewModel instances, ServicesViewModel services)
    {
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
        AutoButton.Content = Strings.Get("ServiceStartAutomatic");
        ManualButton.Content = Strings.Get("ServiceStartManual");
        InstallButton.Content = Strings.Get("ServiceInstall");
        UninstallButton.Content = Strings.Get("ServiceUninstall");
        ExtensionVsButton.Content = Strings.Get("ExtensionVsButton");
        ExtensionCodeButton.Content = Strings.Get("ExtensionCodeButton");
        RunAtLoginBox.Content = Strings.Get("RunAtLoginLabel");
        RunAtLoginBox.IsChecked = services.RunAtLoginEnabled;
        services.PropertyChanged += (_, _) => RefreshServiceButtons();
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
        StartupBox.SelectionChanged += (_, _) =>
        {
            if (StartupBox.SelectedItem is ComboBoxItem { Tag: StartupMode mode })
            {
                Mode = mode;
                StartupChanged?.Invoke(mode);
            }
        };

        ClientsTab.Header = Strings.Get("ClientsTab");
        ClientsRefreshButton.Content = Strings.Get("ClientsRefresh");
        ClientsRevokeAllButton.Content = Strings.Get("ClientsRevokeAll");
        ClientsNameColumn.Header = Strings.Get("ClientsColName");
        ClientsRegisteredColumn.Header = Strings.Get("ClientsColRegistered");
        ClientsLastUsedColumn.Header = Strings.Get("ClientsColLastUsed");
        ClientsRevokeColumn.Header = Strings.Get("ClientsColRevoke");
        // Refresh while the Clients tab is the one showing; a repeat refresh is harmless.
        Tabs.SelectionChanged += (_, _) =>
        {
            if (ClientsTab.IsSelected)
            {
                RefreshClientsRequested?.Invoke();
            }
        };

        InitializeSettingsTab();

        // In tray mode, minimizing hides the window to the tray instead of the taskbar.
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && Mode == StartupMode.Tray)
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

