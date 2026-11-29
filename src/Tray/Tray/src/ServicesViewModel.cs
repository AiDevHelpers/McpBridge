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

    public ServicesViewModel(Func<ServiceState> state, ServiceActions actions, RunAtLogin runAtLogin, string sourceFolder)
    {
        _state = state;
        _actions = actions;
        _runAtLogin = runAtLogin;
        _sourceFolder = sourceFolder;
    }

    public ServiceState State => _state();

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
        }
    }

    /// <summary>Called when the service state changes, so the page re-reads the rules and enables the right buttons.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(State));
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
