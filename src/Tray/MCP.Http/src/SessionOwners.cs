using System.Collections.Concurrent;
using System.Net;

namespace AiDevHelpers.MCP.Http;

/// <summary>
/// The timer owner key each MCP session reported (the shim's X-Timer-Owner header), by session id. Forgetting a session removes only its own entry,
/// so a reopened session with the same key keeps the key it shares with the session it replaced.
/// </summary>
public sealed class SessionOwners : AiDevHelpers.MCP.Core.Services.ITimerOwners
{
    private readonly ConcurrentDictionary<string, string> _ownerBySession = new();

    public void Record(string sessionId, string ownerKey) => _ownerBySession[sessionId] = ownerKey;

    public string? OwnerOf(string sessionId) => _ownerBySession.TryGetValue(sessionId, out var key) ? key : null;

    public void Forget(string sessionId) => _ownerBySession.TryRemove(sessionId, out _);

    /// <summary>The header is trusted only with auth on and a loopback peer; otherwise the raw session id stays the owner.</summary>
    public static bool Trusted(string? ownerHeader, bool requireAuth, IPAddress? peer) =>
        requireAuth && !string.IsNullOrEmpty(ownerHeader) && peer is not null && IPAddress.IsLoopback(peer);
}
