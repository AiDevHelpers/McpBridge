using AiDevHelpers.Common;
using AiDevHelpers.Common.Logon;
using System.Drawing;
using System.Security.Principal;
using System.IO;
using System.Net.Http;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using H.NotifyIcon;
using System.Reactive.Concurrency;
using AiDevHelpers.Bridge;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.ScriptHelper.Core;

using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Helpers.LogSink;

namespace AiDevHelpers.Tray;

/// <summary>The tray icon, its menu, the Status window, toasts, and the approval pipe. Lives for the whole tray session.</summary>
public sealed class TrayApp : IDisposable
{
    public static readonly int Port = McpPortSettings.Read(McpPortSettings.DefaultPath);
    private const string ServiceName = "AiDevHelpers";

    private readonly TaskbarIcon _icon;
    private readonly ContextMenu _trayMenu;
    private readonly StatusViewModel _status;
    private readonly CompositeDisposable _feeds = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly AlwaysAllowStore _alwaysAllow = new(AlwaysAllowStore.DefaultPath());
    private readonly InstancesViewModel _instances;
    private readonly OpenFileWatcher _openFiles;
    private readonly InstanceActions _actions;
    private readonly StatusWindow _window;

    /// <summary>The tray is its own composition root: it talks to the IDEs through the same bridge type the server uses.</summary>
    private readonly IIdeBridge _ide = new IdeInstanceBridge();

    /// <summary>The Clients tab's data. The tray updates it; the window draws from it.</summary>
    private readonly ClientsViewModel _clients = new();
    private readonly ServicesViewModel _services;
    private readonly Window _menuOwner;
    private TrayIconState? _previous;

    public TrayApp()
    {
        var handler = new SocketsHttpHandler();
        var healthz = new Uri($"http://127.0.0.1:{Port}/healthz");
        var statusFile = Path.Combine(
            Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData", "AiDevHelpers", "mcp-http", "status.json");
        var health = HealthFeed.Watch(handler, healthz, () => File.Exists(statusFile) ? File.ReadAllText(statusFile) : null, TimeSpan.FromSeconds(5));
        var service = Observable.Interval(TimeSpan.FromSeconds(5))
            .StartWith(0L)
            .Select(_ => ServiceStatus.Read(ServiceName))
            .DistinctUntilChanged();

        // The UI thread's context exists here because the WPF Application was created first.
        var ui = new System.Reactive.Concurrency.SynchronizationContextScheduler(SynchronizationContext.Current!);
        _status = new StatusViewModel(health, service, Port, ui);

        // The IDE instances: read off the UI thread every 5 s, validated, turned into rows, then bound on the UI thread.
        var rowBuilder = new InstanceRowBuilder(InstanceProcessFacts.StartedAt, InstanceProcessFacts.OwnerOf, GitWorktree.RootFor, GitWorktree.BranchFor);
        _openFiles = new OpenFileWatcher((pipe, onEvent, ct) =>
            InstanceEventsClient.RunAsync(pipe, onEvent, TimeSpan.FromSeconds(45), _ => { }, ct));
        var instanceList = InstanceFeed.Watch(ValidInstances, TimeSpan.FromSeconds(5), TaskPoolScheduler.Default).Replay(1).RefCount();
        _feeds.Add(instanceList.Subscribe(list => _openFiles.Sync(list)));
        var recentRepos = new RecentRepos(RecentRepos.DefaultPath);
        _feeds.Add(instanceList.Subscribe(list =>
        {
            foreach (var root in list.Select(i => i.SolutionPath).OfType<string>().Select(GitWorktree.RootFor).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                recentRepos.Add(root);
            }
        }));
        var rows = instanceList
            .Select(list => (IReadOnlyList<InstanceRow>)list.Select(rowBuilder.Build).OfType<InstanceRow>().ToList())
            .CombineLatest(_openFiles.Snapshots, (instanceRows, files) => InstanceRowFiles.WithFiles(instanceRows, files));
        _instances = new InstancesViewModel(rows, ui);
        _actions = new InstanceActions(
            (action, args, pid, ct) => _ide.CallRawAsync(action, args, null, ct, instancePid: pid),
            instance => Application.Current.Dispatcher.InvokeAsync(() => ConfirmDialog.Ask(
                Strings.Get("ConfirmCloseTitle"),
                Strings.Format("ConfirmClosePrompt", instance.Ide, Path.GetFileName(instance.SolutionPath ?? string.Empty), instance.Pid))).Task.Unwrap());
        _status.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StatusViewModel.Icon))
            {
                OnIconChanged();
            }
        };

        // The menu is opened by hand on right-click, from the owner window below. H.NotifyIcon's own popup closes as soon as it
        // opens, because its owner window never has focus.
        _trayMenu = BuildMenu();
        _icon = new TaskbarIcon
        {
            ToolTipText = "AiDevHelpers",
            Icon = MakeIcon(TrayIconState.Disconnected),
        };
        _icon.TrayLeftMouseUp += (_, _) => ShowStatus();

        // The main window: created once; closing it hides it, minimizing follows the start setting.
        var serviceState = ServiceState.NotInstalled;
        var packageFolder = AppContext.BaseDirectory;
        var scriptHelper = AiDevHelpers.Core.ConfigRepository.FromEnvironment().ScriptHelper;
        // One instance for the Services page and the start dropdown, so both read and write the same logon settings.
        var logon = new LogonToggles(
            new RegistryLogonRegistry(),
            WindowsIdentity.GetCurrent().User?.Value,
            new BrokerAtLogonWriter(new UacScriptRunner(packageFolder)),
            AdministratorAccount.IsAdministrator);
        _services = new ServicesViewModel(
            () => serviceState,
            new ServiceActions(
                new WindowsServiceControl(ServiceName),
                new UacScriptRunner(packageFolder),
                PackageScripts.ServiceInstall,
                PackageScripts.ServiceUninstall,
                PackageScripts.ServiceReinstall),
            packageFolder,
            new SystemProcessList(),
            new PwshScriptRunner(),
            packageFolder,
            startType: () => ServiceStatus.StartType(ServiceName),
            elevated: new ElevClientRunner(Path.Combine(packageFolder, "scripthelper.exe"), packageFolder),
            broker: BrokerStatusSource(scriptHelper),
            // The Services page's Start and Restart are later requests: they bypass the decline cooldown, and share the logon check's session.
            brokerStart: ct => TrayBroker.Session.EnsureRunningAsync(ct, bypassCooldown: true),
            brokerStopper: new UacScriptRunner(packageFolder),
            logon: logon);
        StartBrokerPolling();

        _feeds.Add(service.ObserveOn(ui).Subscribe(s =>
        {
            serviceState = s;
            _services.Refresh();
        }));
        _indexerPage = new IndexerViewModel(
            new IndexerClient(),
            IndexerSettingsFile.DefaultPath(),
            folder =>
            {
                Directory.CreateDirectory(folder);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = true })?.Dispose();
            });
        var logDirectory = LogFolders.Default;
        var traySink = new LogFileSink(logDirectory, "tray", maxBytes: 20_000_000, retainFiles: 10);
        traySink.Write($"run started, pid {Environment.ProcessId}");
        System.Diagnostics.Trace.Listeners.Add(new LogSinkTraceListener(traySink));
        var logsPage = new LogsViewModel(
            logDirectory,
            new WindowsEventLogSource(),
            () => ValidInstances().Where(i => i.Ide == "VsCode").SelectMany(i => i.LogRoots).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        _policyPage = new PolicyViewModel(TrayPolicyClient.SetAsync);
        var allowedPage = new AlwaysAllowViewModel(_alwaysAllow);
        var about = AboutInfo.Read(packageFolder);
        _window = new StatusWindow(
            _status,
            _instances,
            _services,
            _clients,
            _indexerPage,
            logsPage,
            _policyPage,
            allowedPage,
            about,
            () => AboutDiagnostics.Build(
                about,
                serviceState,
                _instances.Rows.ToList(),
                Environment.UserName,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
            () => recentRepos.All());
        var secretsIndex = SecretsPaths.Under(AiDevHelpers.Core.ConfigRepository.FromEnvironment().ScriptHelper.DataRoot).Index;
        _window.InitializeSecretsTab(new SecretsViewModel(new ElevatedSecretsHelper(packageFolder), () => SecretsIndex.Read(secretsIndex)));
        _window.PolicyApplied += () => _ = RefreshPolicyAsync();
        StartPolicyPolling();
        StartIndexerPolling();
        _window.CloseRequested += row => _ = CloseInstanceAsync(row);
        var settings = TraySettings.Read(TraySettings.DefaultPath);
        // Computed once: the same plan drives the dropdown and the show/hide switch below. SetMode runs before StartupChanged is
        // subscribed, so loading never writes the settings file or the tray value.
        var plan = StartupPlan.For(settings.Startup, logon.TrayRead());
        _window.SetMode(plan.Mode);
        _window.StartupChanged += mode =>
        {
            var saved = StartupChoice.Apply(mode, TraySettings.DefaultPath, logon);
            if (!saved.Ok)
            {
                System.Diagnostics.Trace.TraceWarning($"Start setting not saved: {saved.Message}");
                _icon.ShowNotification("AiDevHelpers", Strings.Format("StartupSaveFailed", saved.Message));
            }

            // After every attempt, not only a success: a failed write can leave the stored value changed.
            _services.NotifyTrayChanged();
        };
        _window.SetEdition(GlobalEdition.Read(GlobalEdition.DefaultPath) ?? "Normal");
        _window.EditionChanged += edition => _ = SaveEditionAsync(edition);
        StartClientsPolling();
        _window.RevokeClientRequested += row => _ = RevokeClientAsync(row);
        _window.RevokeAllClientsRequested += () => _ = RevokeAllClientsAsync();
        switch (plan.Show)
        {
            case StartupShow.Normal:
                ShowStatus();
                break;
            case StartupShow.Minimized:
                _window.Show();
                _window.WindowState = WindowState.Minimized;
                break;
        }

        // A hidden owner window, activated on right-click, so the context menu opens and closes as a menu should.
        _menuOwner = new Window
        {
            Width = 0,
            Height = 0,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            // Must be activatable: a window that never takes focus closes its context menu as soon as it opens.
            ShowActivated = true,
            Left = -32000,
            Top = -32000,
        };
        _menuOwner.Show();
        // Keep the owner out of Alt-Tab; it only exists to take focus for the tray menu.
        ToolWindowStyle.Hide(_menuOwner);
        _icon.TrayRightMouseUp += (_, _) =>
        {
            _menuOwner.Activate();
            _trayMenu.PlacementTarget = _menuOwner;
            _trayMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            // Open after the mouse-up has been fully handled, so the shell does not take the focus back and close the menu.
            Application.Current.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => _trayMenu.IsOpen = true);
        };
        _icon.ForceCreate();
    }

    /// <summary>Serves approval requests from the MCP server until the tray exits.</summary>
    public Task RunApprovalsAsync() =>
        ApprovalPipeHost.RunAsync(ApprovalWire.PipeNameForCurrentUser(), AskAsync, _stop.Token, decideConnect: AskConnectAsync);

    /// <summary>Serves secret-use prompts from the broker until the tray exits. A failed host start leaves prompts unanswered, which deny.</summary>
    public Task RunSecretPromptsAsync() =>
        SecretPromptHost.RunAsync(
            SecretPromptWire.PipeNameForCurrentUser(),
            (display, wait) => Application.Current.Dispatcher.InvokeAsync(() => SecretPromptWindow.Ask(display, wait)).Task.Unwrap(),
            _stop.Token);

    public void Dispose()
    {
        _stop.Cancel();
        _feeds.Dispose();
        _status.Dispose();
        _instances.Dispose();
        _openFiles.Dispose();
        _icon.Dispose();
        _menuOwner.Dispatcher.BeginInvoke(_menuOwner.Close);
    }

    /// <summary>Closes the instance on a row, after the person's yes, and tells the outcome.</summary>
    private async Task CloseInstanceAsync(InstanceRow row)
    {
        var instance = new VsInstance(row.Pid, $"AiDevHelpers.VS.{row.Pid}", row.Path, DateTime.UtcNow, row.Ide, []);
        var result = await _actions.CloseAsync(instance, CancellationToken.None);
        _icon.ShowNotification("AiDevHelpers", result.Message);
    }

    /// <summary>The manifests the page may show: each one is checked, and a refused one is traced with its reason.</summary>
    private IReadOnlyList<AiDevHelpers.IdeHelpers.Core.VsInstance> ValidInstances() =>
        _ide.ListRunning()
            .Where(instance =>
            {
                var problem = InstanceValidator.Problem(instance);
                if (problem is not null)
                {
                    System.Diagnostics.Trace.TraceWarning($"IDE manifest for pid {instance.Pid} refused: {problem}");
                }

                return problem is null;
            })
            .ToList();

    /// <summary>Asks the MCP server for the client list and shows it in the Clients tab.</summary>
    /// <summary>Reads the elevation broker's heartbeat for the Services page. Read-only: it never starts or stops the broker.</summary>
    private static Func<BrokerStatusReport> BrokerStatusSource(AiDevHelpers.Core.ScriptHelperConfig config) =>
        () => BrokerStatusReader.Read(
            config.HeartbeatPath,
            DateTime.UtcNow,
            exe => BrokerInstall.IsTrusted(exe, config.InstallDirectory, config.DataRoot),
            TimeSpan.FromSeconds(5));

    /// <summary>Re-reads the broker state every 5 seconds while the tray runs.</summary>
    private void StartBrokerPolling()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) => _services.RefreshBroker();
        timer.Start();
        _services.RefreshBroker();
    }

    /// <summary>
    /// Keeps the Clients list current: the view model is refreshed on a short timer while the tray runs, and right after each change.
    /// A refresh that is still running is not started again.
    /// </summary>
    private void StartClientsPolling()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) => _ = RefreshClientsAsync();
        timer.Start();
        _ = RefreshClientsAsync();
    }

    private readonly IndexerViewModel _indexerPage;
    private bool _indexerRefreshing;

    /// <summary>Keeps the Indexer page current on a timer; a refresh that is still running is not started again.</summary>
    private void StartIndexerPolling()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += async (_, _) =>
        {
            if (_indexerRefreshing)
            {
                return;
            }

            _indexerRefreshing = true;
            try
            {
                await _indexerPage.RefreshAsync();
            }
            finally
            {
                _indexerRefreshing = false;
            }
        };
        timer.Start();
    }

    private PolicyViewModel? _policyPage;
    private static readonly HttpClient PolicyHttp = new() { Timeout = TimeSpan.FromSeconds(3) };

    /// <summary>Reads what the server is using from /healthz every few seconds, so the Policy tab shows whether an Apply took effect.</summary>
    private void StartPolicyPolling()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) => _ = RefreshPolicyAsync();
        timer.Start();
        _ = RefreshPolicyAsync();
    }

    /// <summary>Sends the chosen global edition to the Host. A refusal is shown and the box goes back to the saved value.</summary>
    private async Task SaveEditionAsync(string edition)
    {
        var reply = await GlobalEditionClient.SetAsync(edition, CancellationToken.None);
        if (!reply.Ok)
        {
            _window.SetEdition(GlobalEdition.Read(GlobalEdition.DefaultPath) ?? "Normal");
            MessageBox.Show(reply.Message, "AiDevHelpers", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task RefreshPolicyAsync()
    {
        PolicyStatus? status = null;
        try
        {
            var body = await PolicyHttp.GetStringAsync(new Uri($"http://127.0.0.1:{Port}/healthz"));
            status = PolicyHealth.Parse(body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // The server is not running; the tab says so.
        }

        _policyPage?.ShowServer(status);
    }

    private bool _clientsRefreshing;

    private async Task RefreshClientsAsync()
    {
        if (_clientsRefreshing)
        {
            return;
        }

        _clientsRefreshing = true;
        try
        {
            await RefreshClientsCoreAsync();
        }
        finally
        {
            _clientsRefreshing = false;
        }
    }

    private async Task RefreshClientsCoreAsync()
    {
        var clients = await ClientAdminPipe.ListAsync(ClientAdminWire.PipeNameForCurrentUser(), CancellationToken.None);
        if (clients is null)
        {
            _clients.Update(Array.Empty<ClientRow>(), Strings.Get("ClientsUnavailable"));
            return;
        }

        var rows = ClientRows.From(clients, Strings.Get("ClientsNever"), Strings.Get("ClientsRevokeButton"));
        _clients.Update(rows, rows.Count == 0 ? Strings.Get("ClientsEmpty") : null);
    }

    /// <summary>Revokes one client after the person confirms, then refreshes the list.</summary>
    private async Task RevokeClientAsync(ClientRow row)
    {
        var confirmed = await ConfirmDialog.Ask(Strings.Get("ClientsRevokeTitle"), Strings.Format("ClientsRevokeText", row.Name));
        if (confirmed)
        {
            await ClientAdminPipe.RevokeAsync(ClientAdminWire.PipeNameForCurrentUser(), row.ClientId, CancellationToken.None);
        }

        await RefreshClientsAsync();
    }

    /// <summary>Revokes every listed client after one confirmation, then refreshes the list.</summary>
    private async Task RevokeAllClientsAsync()
    {
        var pipe = ClientAdminWire.PipeNameForCurrentUser();
        var clients = await ClientAdminPipe.ListAsync(pipe, CancellationToken.None);
        if (clients is null || clients.Count == 0)
        {
            await RefreshClientsAsync();
            return;
        }

        var confirmed = await ConfirmDialog.Ask(Strings.Get("ClientsRevokeAllTitle"), Strings.Format("ClientsRevokeAllText", clients.Count));
        if (confirmed)
        {
            foreach (var client in clients)
            {
                await ClientAdminPipe.RevokeAsync(pipe, client.ClientId, CancellationToken.None);
            }
        }

        await RefreshClientsAsync();
    }

    /// <summary>A client's request to connect. Only Allow once says yes; there is no "always" for connections.</summary>
    private async Task<ClientConnectDecision> AskConnectAsync(ClientConnectRequest request)
    {
        try
        {
            return await Application.Current.Dispatcher.InvokeAsync(() => ClientConnectWindow.Ask(request)).Task.Unwrap();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The prompt could not be shown: refuse (fail closed).
            System.Diagnostics.Trace.TraceWarning($"Client connection prompt failed: {ex.Message}");
            return new ClientConnectDecision(false);
        }
    }

    private async Task<bool> AskAsync(ApprovalRequest request)
    {
        if (_alwaysAllow.Covers(request))
        {
            return true;
        }

        var answer = await Application.Current.Dispatcher.InvokeAsync(() => ApprovalWindow.Ask(request)).Task.Unwrap();
        if (answer == ApprovalAnswer.AllowAlways)
        {
            try
            {
                _alwaysAllow.Add(request.ToolName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The call still runs this once; the choice just is not kept.
                System.Diagnostics.Trace.TraceWarning($"Always-allow for {request.ToolName} not saved: {ex.Message}");
            }
        }

        return answer is ApprovalAnswer.AllowOnce or ApprovalAnswer.AllowAlways;
    }

    private void OnIconChanged()
    {
        var current = _status.Icon;
        // A new Icon per change: the tray icon disposes the one it replaces, so a cached one cannot be shown again.
        _icon.Icon = MakeIcon(current);
        var text = TrayNotifications.For(_previous, current);
        if (text is not null)
        {
            _icon.ShowNotification("AiDevHelpers", text);
        }

        _previous = current;
    }

    private void ShowStatus()
    {
        _window.Show();
        _window.Activate();
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        var open = new MenuItem { Header = Strings.Get("OpenStatus") };
        open.Click += (_, _) => ShowStatus();
        var exit = new MenuItem { Header = Strings.Get("ExitTray") };
        exit.Click += (_, _) =>
        {
            // Tell the service this quit is deliberate, so the watchdog does not relaunch the tray. If the service cannot be
            // reached the tray still exits; the next logon starts it again.
            QuitClient.Send(AiDevHelpers.Tray.Contracts.TrayVerb.Quit);
            _window.AllowClose();
            ProcessStopper.Record("tray application exit", "tray quit");
            Application.Current.Shutdown();
        };
        var clearAlways = new MenuItem { Header = Strings.Get("ClearAlwaysAllow") };
        clearAlways.Click += (_, _) =>
        {
            _alwaysAllow.Clear();
            _icon.ShowNotification("AiDevHelpers", Strings.Get("AlwaysAllowCleared"));
        };
        menu.Items.Add(open);
        menu.Items.Add(clearAlways);
        var hooks = new MenuItem { Header = Strings.Get("HooksMenu") };
        menu.Opened += async (_, _) => await RefreshHooksAsync(hooks);
        menu.Items.Add(hooks);
        menu.Items.Add(exit);
        return menu;
    }

    /// <summary>Rebuilds the Hooks submenu from the shared installer: one checkable item per hook, with its current state.</summary>
    private async Task RefreshHooksAsync(MenuItem hooks)
    {
        hooks.Items.Clear();
        if (!HookMenu.IsInstalled())
        {
            hooks.Items.Add(new MenuItem { Header = Strings.Get("HooksNotInstalled"), IsEnabled = false });
            return;
        }

        IReadOnlyList<RepoHook> statuses;
        try
        {
            statuses = await HookMenu.StatusAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            hooks.Items.Add(new MenuItem { Header = ex.Message, IsEnabled = false });
            return;
        }

        foreach (var hook in statuses)
        {
            var item = new MenuItem { Header = hook.Name, IsCheckable = true, IsChecked = hook.Installed };
            item.Click += async (_, _) =>
            {
                try
                {
                    // IsChecked already holds the new state: a tick installs the hook, a cleared tick removes it.
                    await HookMenu.SetAsync(item.IsChecked == true, CancellationToken.None);
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
                {
                    _icon.ShowNotification("AiDevHelpers", Strings.Format("HookFailed", ex.Message));
                }

                await RefreshHooksAsync(hooks);
            };
            hooks.Items.Add(item);
        }
    }
    /// <summary>The tray icon is the ADH logo (the app's own icon) in every state; the state colors are on the pages.</summary>
    private static System.Drawing.Icon MakeIcon(TrayIconState state) =>
        System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!;
}

