namespace AiDevHelpers.MCP.Core.Services;

/// <summary>The timer owner key a session reported (the shim's X-Timer-Owner header), or null. The HTTP host supplies it.</summary>
public interface ITimerOwners
{
    string? OwnerOf(string sessionId);
}

/// <summary>Who owns a session's timers: its owner key when one was recorded, otherwise the session id. No session is the stdio owner.</summary>
public static class TimerOwner
{
    public static string Of(string? sessionId, ITimerOwners? owners)
    {
        if (string.IsNullOrEmpty(sessionId))
        {
            return string.Empty;
        }

        return owners?.OwnerOf(sessionId) ?? sessionId;
    }
}
