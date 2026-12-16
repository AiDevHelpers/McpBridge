using System.Collections.Concurrent;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>One value per session id, found by owner. The newest session for an owner wins; forgetting a session leaves the others alone.</summary>
public sealed class OwnerIndex<T> where T : class
{
    private readonly ConcurrentDictionary<string, (T Value, long Seq)> _bySession = new(StringComparer.Ordinal);
    private long _seq;

    public void Remember(string sessionId, T value) => _bySession[sessionId] = (value, Interlocked.Increment(ref _seq));

    public void Forget(string sessionId) => _bySession.TryRemove(sessionId, out _);

    public T? Find(string sessionId) => _bySession.TryGetValue(sessionId, out var entry) ? entry.Value : null;

    /// <summary>The newest value whose session maps to the owner, or null.</summary>
    public T? FindForOwner(string owner, Func<string, string> ownerOf) =>
        _bySession
            .Where(pair => string.Equals(ownerOf(pair.Key), owner, StringComparison.Ordinal))
            .OrderByDescending(pair => pair.Value.Seq)
            .Select(pair => pair.Value.Value)
            .FirstOrDefault();

    public IReadOnlyList<KeyValuePair<string, T>> All() =>
        _bySession.Select(pair => new KeyValuePair<string, T>(pair.Key, pair.Value.Value)).ToList();
}
