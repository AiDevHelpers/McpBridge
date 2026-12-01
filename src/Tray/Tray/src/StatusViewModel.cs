using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AiDevHelpers.Tray;

/// <summary>
/// The Status page's state, fed by the MCP server's reading and the service state. Every property is set from those streams, so the
/// page only binds to these properties.
/// </summary>
public sealed class StatusViewModel : ObservableObject, IDisposable
{
    private readonly IDisposable _subscription;
    private HealthSnapshot? _health;
    private ServiceState? _service;
    private TrayIconState _icon = TrayIconState.Disconnected;
    private string _headline = Strings.Get("CheckingServer");
    private int? _sessions;

    public StatusViewModel(IObservable<HealthSnapshot> health, IObservable<ServiceState> service, int port, IScheduler scheduler)
    {
        Endpoint = $"http://127.0.0.1:{port}/mcp";
        Port = port;
        _subscription = new CompositeDisposable(
            health.ObserveOn(scheduler).Subscribe(h =>
            {
                _health = h;
                Apply();
            }),
            service.ObserveOn(scheduler).Subscribe(s =>
            {
                _service = s;
                Apply();
            }));
    }

    public int Port { get; }

    public string Endpoint { get; }

    public TrayIconState Icon
    {
        get => _icon;
        private set
        {
            if (SetProperty(ref _icon, value))
            {
                OnPropertyChanged(nameof(IconText));
                OnPropertyChanged(nameof(StatusBrush));
            }
        }
    }

    public string Headline
    {
        get => _headline;
        private set
        {
            if (SetProperty(ref _headline, value))
            {
                OnPropertyChanged(nameof(ServiceLine));
                OnPropertyChanged(nameof(ServiceValue));
            }
        }
    }

    /// <summary>The status lines as a label and a value, so the page can set the label in bold.</summary>
    public string ServiceLabel => Strings.Get("ServiceLabel") + " ";

    public string ServiceValue => Headline;

    public string SessionsLabel => Strings.Get("SessionsLabel") + " ";

    public string SessionsValue => Sessions is { } count
        ? count.ToString(System.Globalization.CultureInfo.CurrentCulture)
        : Strings.Get("SessionsUnknown");

    public string EndpointLabel => Strings.Get("EndpointLabel") + " ";

    public string EndpointValue => Endpoint;

    /// <summary>The page's title, localized.</summary>
    public string Title => Strings.Get("McpServerTitle");

    /// <summary>The service line: the service's state, localized.</summary>
    public string ServiceLine => Strings.Format("ServiceLine", Headline);

    public int? Sessions
    {
        get => _sessions;
        private set
        {
            if (SetProperty(ref _sessions, value))
            {
                OnPropertyChanged(nameof(SessionsText));
                OnPropertyChanged(nameof(SessionsValue));
            }
        }
    }

    /// <summary>The endpoint line, localized.</summary>
    public string EndpointText => Strings.Format("EndpointLine", Endpoint);

    /// <summary>The session count line, localized; "not reported" when the server gives no count.</summary>
    public string SessionsText => Strings.Format(
        "SessionsLine",
        Sessions is { } count ? count.ToString(System.Globalization.CultureInfo.CurrentCulture) : Strings.Get("SessionsUnknown"));

    /// <summary>The tray state line, localized.</summary>
    public string IconText => Strings.Format("TrayStateLine", Strings.Get(IconStateKey(Icon)));

    /// <summary>The status ball's color for the current state.</summary>
    public Brush StatusBrush => Icon switch
    {
        TrayIconState.Running => Brushes.SeaGreen,
        TrayIconState.Degraded => Brushes.Goldenrod,
        TrayIconState.Disconnected => Brushes.Gray,
        _ => Brushes.Firebrick,
    };

    private static string IconStateKey(TrayIconState state) => state switch
    {
        TrayIconState.Running => "StateRunning",
        TrayIconState.Degraded => "StateDegraded",
        TrayIconState.Stopped => "StateStopped",
        _ => "StateDisconnected",
    };

    public void Dispose() => _subscription.Dispose();

    private void Apply()
    {
        if (_service is null && _health is null)
        {
            return;
        }

        var health = _health ?? new HealthSnapshot(TrayConnection.Disconnected, "no reading yet");
        var service = _service ?? ServiceState.NotInstalled;
        Icon = TrayStatus.IconFor(health, service);
        Sessions = health.State == TrayConnection.Connected ? health.Sessions : null;
        Headline = HeadlineFor(health, service);
    }

    private string HeadlineFor(HealthSnapshot health, ServiceState service) =>
        health.State switch
        {
            TrayConnection.Connected when service == ServiceState.Running => Strings.Get("Running"),
            TrayConnection.Connected => Strings.Get("RunningServiceNot"),
            TrayConnection.PortConflict => Strings.Format("PortInUse", Port),
            _ when service is ServiceState.Stopped or ServiceState.NotInstalled => Strings.Get("ServiceStopped"),
            _ => Strings.Get("ServerNotReachable"),
        };
}

