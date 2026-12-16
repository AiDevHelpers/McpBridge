using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>
/// The Services page's state (unit 8.5). Commands are offered only when ServiceActionRules allow them and nothing else is running.
/// Failures go to the status line; the run-at-login toggle writes the Run key.
/// </summary>
public sealed class ServicesViewModel : ObservableObject
{
    private readonly Func<ServiceState> _state;
    private readonly ServiceActions _actions;
    private readonly RunAtLogin _runAtLogin;
    private readonly string _sourceFolder;
    private bool _busy;
    private string _statusLine = string.Empty;

    private readonly IProcessList? _processes;
    private readonly IScriptRunner? _scripts;
    private readonly string _scriptsFolder;
    private readonly Func<ServiceStartType?>? _startType;
    private readonly IElevatedRunner? _elevated;

    public ServicesViewModel(
        Func<ServiceState> state,
        ServiceActions actions,
        RunAtLogin runAtLogin,
        string sourceFolder,
        IProcessList? processes = null,
        IScriptRunner? scripts = null,
        string? scriptsFolder = null,
        Func<ServiceStartType?>? startType = null,
        IElevatedRunner? elevated = null)
    {
        _elevated = elevated;
        _startType = startType;
        _state = state;
        _actions = actions;
        _runAtLogin = runAtLogin;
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
        private set => SetProperty(ref _busy, value);
    }

    public string StatusLine
    {
        get => _statusLine;
        private set => SetProperty(ref _statusLine, value);
    }

    public bool RunAtLoginEnabled => _runAtLogin.IsEnabled;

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
            // The uninstall stops this tray before it returns, so the sign-in entry is removed first, as the signed-in user.
            if (action == ServiceAction.Uninstall)
            {
                _runAtLogin.Disable();
                OnPropertyChanged(nameof(RunAtLoginEnabled));
            }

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

    /// <summary>Called when the service state changes, so the page re-reads the rules and enables the right buttons.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StateBrush));
        OnPropertyChanged(nameof(StartType));
        OnPropertyChanged(nameof(RunAtLoginEnabled));
    }

    public void SetRunAtLogin(bool enabled)
    {
        if (enabled)
        {
            _runAtLogin.Enable();
        }
        else
        {
            _runAtLogin.Disable();
        }

        OnPropertyChanged(nameof(RunAtLoginEnabled));
    }
}
