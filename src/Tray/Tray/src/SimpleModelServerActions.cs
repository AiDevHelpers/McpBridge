namespace AiDevHelpers.Tray;

/// <summary>The button the Services page offers for SimpleModelServer.</summary>
public enum SimpleModelServerAction
{
    /// <summary>No button: nothing to do, or a service change is already under way.</summary>
    None,

    /// <summary>Not installed: run the installer from the latest release.</summary>
    Install,

    /// <summary>Older than the minimum: run the latest release's installer over the install.</summary>
    Upgrade,

    /// <summary>Installed, Running, but not answering: restart the service (no installer run, per decision D2).</summary>
    Repair,

    /// <summary>Installed and stopped: start the service.</summary>
    Start,
}

/// <summary>Chooses the SimpleModelServer button from the version state and the service state.</summary>
public static class SimpleModelServerActions
{
    public static SimpleModelServerAction Choose(SimpleModelServerState state, ServiceState service)
    {
        if (service == ServiceState.Transitioning)
        {
            return SimpleModelServerAction.None;
        }

        if (state == SimpleModelServerState.Current)
        {
            return service == ServiceState.Stopped ? SimpleModelServerAction.Start : SimpleModelServerAction.None;
        }

        if (service == ServiceState.NotInstalled)
        {
            return SimpleModelServerAction.Install;
        }

        if (state == SimpleModelServerState.Outdated)
        {
            return SimpleModelServerAction.Upgrade;
        }

        // Missing: nothing answers on 11435. Running but silent means Repair; stopped means Start.
        return service == ServiceState.Stopped ? SimpleModelServerAction.Start : SimpleModelServerAction.Repair;
    }
}
