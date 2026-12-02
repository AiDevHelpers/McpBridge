using AiDevHelpers.Helpers.WindowsSession;

namespace AiDevHelpers.Host;

/// <summary>Whether a running tray has stopped reporting that its UI is alive.</summary>
public interface ITrayHeartbeat
{
    /// <summary>True when the tray reported before and not within <paramref name="limit"/> of <paramref name="now"/>.</summary>
    bool IsStale(uint session, DateTime now, TimeSpan limit);
}

/// <summary>Stops a tray in a session.</summary>
public interface ITrayKiller
{
    void Kill(uint session);
}

/// <summary>
/// Reads the tray's heartbeat file: <c>%ProgramData%\AiDevHelpers\tray\&lt;sid&gt;\heartbeat</c>, written by the tray's UI thread
/// every 15 seconds. A tray that never wrote one is not judged, so a fresh start is not killed.
/// </summary>
public sealed class FileTrayHeartbeat(string dir) : ITrayHeartbeat
{
    public bool IsStale(uint session, DateTime now, TimeSpan limit)
    {
        var sid = UserSession.GetUserSid(session)?.Value;
        if (sid is null)
        {
            return false;
        }

        var path = Path.Combine(dir, sid, "heartbeat");
        if (!File.Exists(path))
        {
            return false;
        }

        return now - File.GetLastWriteTimeUtc(path) > limit;
    }
}
