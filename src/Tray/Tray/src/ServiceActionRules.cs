namespace AiDevHelpers.Tray;

/// <summary>Actions the Services page can offer for the AiDevHelpers service.</summary>
public enum ServiceAction
{
    Install,
    Uninstall,
    Reinstall,
    Start,
    Stop,
    Restart,
    StartupAutomatic,
    StartupManual,
    StartupDisabled,
}

/// <summary>
/// Which service actions the Services page offers in each state (unit 8.1). Nothing is offered while the service is changing state, so a
/// second request cannot race the first. Install is offered only when the service is missing; everything else only when it is installed.
/// </summary>
public static class ServiceActionRules
{
    public static IReadOnlySet<ServiceAction> Allowed(ServiceState state) => state switch
    {
        ServiceState.NotInstalled => new HashSet<ServiceAction> { ServiceAction.Install },
        ServiceState.Running => new HashSet<ServiceAction> { ServiceAction.Stop, ServiceAction.Restart, ServiceAction.Reinstall, ServiceAction.Uninstall, ServiceAction.StartupAutomatic, ServiceAction.StartupManual, ServiceAction.StartupDisabled },
        ServiceState.Stopped => new HashSet<ServiceAction> { ServiceAction.Start, ServiceAction.Reinstall, ServiceAction.Uninstall, ServiceAction.StartupAutomatic, ServiceAction.StartupManual, ServiceAction.StartupDisabled },
        _ => new HashSet<ServiceAction>(),
    };
}
