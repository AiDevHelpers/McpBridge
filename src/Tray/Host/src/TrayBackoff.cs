namespace AiDevHelpers.Host;

/// <summary>The tray's relaunch policy, set by the watchdog: 5 s, 15 s, 60 s, then 5 min, giving up after 5 consecutive failures.</summary>
public static class TrayBackoff
{
    /// <summary>Consecutive failed starts before the watchdog stops for that session until the next logon.</summary>
    public const int MaxFailures = 5;

    /// <summary>A run that stays up this long resets the failure count.</summary>
    public static readonly TimeSpan HealthyRun = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(5),
    ];

    /// <summary>The wait before the next relaunch, or null to give up.</summary>
    public static TimeSpan? Next(int consecutiveFailures) => RestartBackoff.Next(consecutiveFailures, Delays, MaxFailures);

    /// <summary>The failure count after a tray run that lasted <paramref name="uptime"/>.</summary>
    public static int FailuresAfterRun(int failures, TimeSpan uptime) => uptime >= HealthyRun ? 0 : failures + 1;
}
