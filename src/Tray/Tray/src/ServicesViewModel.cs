using System.Globalization;
using System.Windows.Media;
using AiDevHelpers.Common.Logon;
using AiDevHelpers.ScriptHelper.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>
/// The Services page's state (unit 8.5). Commands are offered only when ServiceActionRules allow them and nothing else is running.
/// Failures go to the status line.
/// </summary>
public sealed class ServicesViewModel : ObservableObject
{
    private readonly Func<ServiceState> _state;
    private readonly ServiceActions _actions;
    private readonly string _sourceFolder;
    private bool _busy;
    private string _statusLine = string.Empty;

    private readonly IProcessList? _processes;
    private readonly IScriptRunner? _scripts;
    private readonly string _scriptsFolder;
    private readonly Func<ServiceStartType?>? _startType;
    private readonly IElevatedRunner? _elevated;
    private readonly Func<BrokerStatusReport>? _broker;
    private readonly Func<CancellationToken, Task<BrokerSessionResult>>? _brokerStart;
    private readonly IElevatedRunner? _brokerStopper;
    private readonly LogonToggles? _logon;
    private BrokerStatusReport? _brokerReport;

    public ServicesViewModel(
        Func<ServiceState> state,
        ServiceActions actions,
        string sourceFolder,
        IProcessList? processes = null,
        IScriptRunner? scripts = null,
        string? scriptsFolder = null,
        Func<ServiceStartType?>? startType = null,
        IElevatedRunner? elevated = null,
        Func<BrokerStatusReport>? broker = null,
        Func<CancellationToken, Task<BrokerSessionResult>>? brokerStart = null,
        IElevatedRunner? brokerStopper = null,
        LogonToggles? logon = null)
    {
        _logon = logon;
        _brokerStopper = brokerStopper;
        _brokerStart = brokerStart;
        _broker = broker;
        _elevated = elevated;
        _startType = startType;
        _state = state;
        _actions = actions;
        _sourceFolder = sourceFolder;
        _processes = processes;
        _scripts = scripts;
        _scriptsFolder = scriptsFolder ?? sourceFolder;
    }

    /// <summary>True when the extension can be installed now: nothing else is running and the page was given the means to run the scripts.</summary>
    public bool CanInstallExtension => !IsBusy && _processes is not null && _scripts is not null;

    /// <summary>
    /// Installs the IDE extension from the package. Refused while Visual Studio runs. Runs the script as the signed-in user; the result
    /// goes to the status line.
    /// </summary>
    public async Task InstallExtensionAsync(ExtensionTarget target, ExtensionMode mode = ExtensionMode.Install)
    {
        if (!CanInstallExtension)
        {
            return;
        }

        var plan = ExtensionInstall.Plan(target, _processes!, _scriptsFolder, mode);
        StatusLine = plan.Message;
        if (!plan.Allowed || plan.Script is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _scripts!.RunAsync(plan.Script, [.. plan.Arguments ?? []], CancellationToken.None).ConfigureAwait(true);
            StatusLine = result.ExitCode == 0 ? result.Message : Strings.Format("ActionExit", result.ExitCode, result.Message);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(CanInstallExtension));
        }
    }

    /// <summary>
    /// Uninstalls SimpleModelServer through its own script, elevated (one UAC prompt through scripthelper). Refused while another
    /// action runs. The result goes to the status line.
    /// </summary>
    public async Task RunSmsUninstallAsync()
    {
        if (IsBusy || _elevated is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _elevated.RunAsync(PackageScripts.SmsUninstall, [], CancellationToken.None).ConfigureAwait(true);
            StatusLine = result.ExitCode == 0 ? result.Message : Strings.Format("ActionExit", result.ExitCode, result.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public ServiceState State => _state();

    /// <summary>The service state's color, for the status ball beside the state.</summary>
    public Brush StateBrush => State switch
    {
        ServiceState.Running => Brushes.SeaGreen,
        ServiceState.Transitioning => Brushes.Goldenrod,
        ServiceState.Stopped => Brushes.Firebrick,
        _ => Brushes.Gray,
    };

    /// <summary>The "Service:" label beside the state, localized.</summary>
    public string ServiceLabelText => Strings.Get("ServiceLabel") + " ";

    /// <summary>
    /// The service's start type as Windows Services shows it (Automatic, Manual, Disabled), null when the service is not installed.
    /// The start-mode dropdown shows this.
    /// </summary>
    public ServiceStartType? StartType => _startType?.Invoke();

    public bool IsBusy
    {
        get => _busy;
        private set
        {
            if (SetProperty(ref _busy, value))
            {
                OnPropertyChanged(nameof(CanSetBrokerAtLogon));
            }
        }
    }

    /// <summary>The "Start the tray when I sign in" checkbox: on unless the value is written as 0 (absent counts as on).</summary>
    public bool TrayAtLogonChecked => _logon?.Tray() == LogonFlag.On;

    /// <summary>The "Ask for elevation when I sign in" checkbox: the machine-wide BrokerAtLogon value.</summary>
    public bool BrokerAtLogonChecked => _logon?.Broker() == LogonFlag.On;

    /// <summary>True when an administrator is signed in and nothing else is running. A standard account cannot change BrokerAtLogon.</summary>
    public bool CanSetBrokerAtLogon => !IsBusy && _logon is { IsAdministrator: true };

    public string TrayAtLogonLabel => Strings.Get("TrayAtLogonLabel");

    public string BrokerAtLogonLabel => Strings.Get("BrokerAtLogonLabel");

    /// <summary>Explains why the elevation checkbox is off for a standard account; empty for an administrator.</summary>
    public string BrokerAtLogonAdminOnlyText => _logon is { IsAdministrator: false } ? Strings.Get("BrokerAtLogonAdminOnly") : string.Empty;

    /// <summary>Warns an administrator that elevation at logon is on but the tray will not start at logon, so it never asks then.</summary>
    public string BrokerAtLogonWarningText =>
        _logon is { IsAdministrator: true } && _logon.Broker() == LogonFlag.On && _logon.Tray() != LogonFlag.On
            ? Strings.Get("BrokerAtLogonNeedsTray")
            : string.Empty;

    /// <summary>Writes the user's TrayAtLogon value. No prompt; refused while another action runs.</summary>
    public void SetTrayAtLogon(bool on)
    {
        if (_logon is null || IsBusy)
        {
            return;
        }

        _logon.SetTray(on);
        NotifyTrayChanged();
    }

    /// <summary>
    /// Re-reads the stored tray value and the warning that depends on it. Safe at any time: it only raises change notices, so the
    /// checkbox and warning follow a dropdown change even when the write failed part way.
    /// </summary>
    public void NotifyTrayChanged()
    {
        OnPropertyChanged(nameof(TrayAtLogonChecked));
        OnPropertyChanged(nameof(BrokerAtLogonWarningText));
    }

    /// <summary>Writes BrokerAtLogon through the elevated writer (one UAC prompt). Only an administrator; the result goes to the status line.</summary>
    public async Task SetBrokerAtLogonAsync(bool on)
    {
        if (!CanSetBrokerAtLogon)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _logon!.SetBrokerAsync(on, CancellationToken.None).ConfigureAwait(true);
            StatusLine = result.ExitCode == 0 ? result.Message : Strings.Format("ActionExit", result.ExitCode, result.Message);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(BrokerAtLogonChecked));
            OnPropertyChanged(nameof(BrokerAtLogonWarningText));
        }
    }

    public string StatusLine
    {
        get => _statusLine;
        private set => SetProperty(ref _statusLine, value);
    }

    /// <summary>Shows a result an earlier run left behind, such as an install that stopped the tray before it could report.</summary>
    public void ShowEarlierResult(string line) => StatusLine = line;

    /// <summary>The MCP service's label on the Services page.</summary>
    public string Title => Strings.Get("McpServiceSection");

    /// <summary>The install section's heading on the Services page.</summary>
    public string InstallTitle => Strings.Get("InstallServices");

    /// <summary>True when the action is allowed now: no other action is running and the state rules offer it.</summary>
    public bool CanRun(ServiceAction action) => !IsBusy && ServiceActionRules.Allowed(State).Contains(action);

    public async Task RunAsync(ServiceAction action)
    {
        if (!CanRun(action))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _actions.RunAsync(action, State, _sourceFolder, CancellationToken.None).ConfigureAwait(true);
            StatusLine = result.Message;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(State));
            OnPropertyChanged(nameof(StateBrush));
            OnPropertyChanged(nameof(StartType));
        }
    }

    /// <summary>The elevation broker's section heading on the Services page.</summary>
    public string BrokerTitle => Strings.Get("BrokerSection");

    /// <summary>Re-reads the broker's heartbeat (read-only; starts and stops nothing). Called on a timer by the tray.</summary>
    public void RefreshBroker()
    {
        _brokerReport = _broker?.Invoke();
        OnPropertyChanged(nameof(BrokerStateText));
        OnPropertyChanged(nameof(BrokerDetailText));
        OnPropertyChanged(nameof(BrokerStateBrush));
        OnPropertyChanged(nameof(BrokerStartLabel));
        OnPropertyChanged(nameof(CanStartBroker));
        OnPropertyChanged(nameof(BrokerStopLabel));
        OnPropertyChanged(nameof(CanStopBroker));
        OnPropertyChanged(nameof(BrokerRestartLabel));
        OnPropertyChanged(nameof(CanRestartBroker));
    }

    /// <summary>The Start button's label on the broker section.</summary>
    public string BrokerStartLabel => Strings.Get("BrokerStart");

    /// <summary>True when Start is offered: the broker is not answering, nothing else is running, and the tray was given a way to start it.</summary>
    public bool CanStartBroker => !IsBusy && _brokerStart is not null && _brokerReport?.State != BrokerState.Answering;

    /// <summary>The Stop button's label on the broker section.</summary>
    public string BrokerStopLabel => Strings.Get("BrokerStop");

    /// <summary>True when Stop is offered: the broker is answering, nothing else is running, and a runner that does not use the broker is available.</summary>
    public bool CanStopBroker => !IsBusy && _brokerStopper is not null && _brokerReport?.State == BrokerState.Answering;

    /// <summary>
    /// Stops the broker through the pinned stop-broker.ps1, with its own UAC prompt: the broker cannot run the script that stops it,
    /// because it would wait for the script while the script waits for it to exit. The result goes to the status line.
    /// </summary>
    public async Task StopBrokerAsync()
    {
        if (!CanStopBroker)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _brokerStopper!.RunAsync(PackageScripts.StopBroker, [], CancellationToken.None).ConfigureAwait(true);
            StatusLine = result.ExitCode == 0 ? Strings.Get("BrokerStopped") : Strings.Format("ActionExit", result.ExitCode, Strings.Get("BrokerStopFailed"));
        }
        finally
        {
            IsBusy = false;
            RefreshBroker();
        }
    }

    /// <summary>The Restart button's label on the broker section.</summary>
    public string BrokerRestartLabel => Strings.Get("BrokerRestart");

    /// <summary>True when Restart is offered: the broker is answering, nothing else is running, and both the stop and the start are available.</summary>
    public bool CanRestartBroker => CanStopBroker && _brokerStart is not null;

    /// <summary>
    /// Restarts the broker: the pinned stop script, then the start. Two UAC prompts, one for each step. The result goes to the status line.
    /// </summary>
    public async Task RestartBrokerAsync()
    {
        if (!CanRestartBroker)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var stopped = await _brokerStopper!.RunAsync(PackageScripts.StopBroker, [], CancellationToken.None).ConfigureAwait(true);
            if (stopped.ExitCode != 0)
            {
                StatusLine = Strings.Format("ActionExit", stopped.ExitCode, Strings.Get("BrokerStopFailed"));
                return;
            }

            var started = await _brokerStart!(CancellationToken.None).ConfigureAwait(true);
            StatusLine = started.Ok ? Strings.Get("BrokerStarted") : started.Reason;
        }
        finally
        {
            IsBusy = false;
            RefreshBroker();
        }
    }

    /// <summary>
    /// Starts the elevated broker. One UAC prompt, and only when it is not already answering. The result goes to the status line.
    /// </summary>
    public async Task StartBrokerAsync()
    {
        if (!CanStartBroker)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _brokerStart!(CancellationToken.None).ConfigureAwait(true);
            StatusLine = result.Ok ? Strings.Get("BrokerStarted") : result.Reason;
        }
        finally
        {
            IsBusy = false;
            RefreshBroker();
        }
    }

    /// <summary>The broker's state as text: answering, not answering, or installed outside the admin-only folder.</summary>
    public string BrokerStateText => _brokerReport?.State switch
    {
        BrokerState.Answering => Strings.Get("BrokerAnswering"),
        BrokerState.UntrustedInstall => Strings.Get("BrokerUntrusted"),
        BrokerState.Silent => Strings.Get("BrokerSilent"),
        _ => Strings.Get("BrokerUnknown"),
    };

    /// <summary>The process id and the last heartbeat time; empty when no heartbeat was ever read.</summary>
    public string BrokerDetailText
    {
        get
        {
            var report = _brokerReport;
            if (report?.LastBeatUtc is not DateTime beat)
            {
                return string.Empty;
            }

            var pid = report.Pid is int id ? id.ToString(CultureInfo.InvariantCulture) : Strings.Get("BrokerNoPid");
            return Strings.Format("BrokerDetail", pid, beat.ToLocalTime().ToString("g", CultureInfo.CurrentUICulture));
        }
    }

    /// <summary>The state's color, for the status ball beside the broker's state.</summary>
    public Brush BrokerStateBrush => _brokerReport?.State switch
    {
        BrokerState.Answering => Brushes.SeaGreen,
        BrokerState.UntrustedInstall => Brushes.Firebrick,
        _ => Brushes.Gray,
    };

    /// <summary>Called when the service state changes, so the page re-reads the rules and enables the right buttons.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StateBrush));
        OnPropertyChanged(nameof(StartType));
    }
}
