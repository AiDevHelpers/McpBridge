using System.Collections.Concurrent;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>The repo root and toolset path a session locked at its first call that found a repo.</summary>
/// <remarks>
/// <see cref="TrustedRoot"/> is the repo the session locked from a call that named no root (the trusted source). An explicit root re-locks the
/// session to that repo, but never replaces the trusted root.
/// </remarks>
public sealed record ToolsetLock(string RepoRoot, string Path, IReadOnlyList<string>? Warnings = null, string? TrustedRoot = null);

/// <summary>
/// Holds the repo and toolset path each chat session locked at its first tool call that found a repo, so a session keeps one path for its lifetime.
/// Sessions are keyed by their MCP session id. The stdio host may have no session id, so all such calls share one process key.
/// The HTTP host serves many sessions in one process, which is why the lock is keyed per session and not held in a static field.
/// </summary>
public sealed class ToolsetSessionLock
{
    /// <summary>The key used when the host gives no session id.</summary>
    public const string ProcessKey = "<process>";

    private readonly ConcurrentDictionary<string, ToolsetLock> _locks = new(StringComparer.Ordinal);

    /// <summary>The lock for a session, or null when none has been taken yet.</summary>
    public ToolsetLock? Find(string? sessionId) =>
        _locks.TryGetValue(Key(sessionId), out var locked) ? locked : null;

    /// <summary>
    /// Locks the session to <paramref name="repoRoot"/>. A call for the repo already locked returns the existing lock without running
    /// <paramref name="resolve"/>. A call that names a different repo re-locks the session and resolves the path again.
    /// </summary>
    public ToolsetLock Lock(string? sessionId, string repoRoot, Func<string> resolve) =>
        Lock(sessionId, repoRoot, () => (resolve(), Array.Empty<string>()), trusted: true);

    /// <summary>
    /// As the path-only overload, and keeps the warnings the resolver returns with the lock, so the first call can report them.
    /// <paramref name="trusted"/> is true when the call named no root: that repo becomes the trusted root. An explicit root keeps the trusted root the session already has.
    /// </summary>
    public ToolsetLock Lock(string? sessionId, string repoRoot, Func<(string Path, IReadOnlyList<string> Warnings)> resolve, bool trusted = false)
    {
        var key = Key(sessionId);
        if (_locks.TryGetValue(key, out var current) && current.RepoRoot == repoRoot)
        {
            return current;
        }

        var (path, warnings) = resolve();
        var trustedRoot = trusted ? repoRoot : _locks.TryGetValue(key, out var earlier) ? earlier.TrustedRoot : null;
        var fresh = new ToolsetLock(repoRoot, ToolsetPaths.Normalize(path), warnings, trustedRoot);
        _locks[key] = fresh;
        return fresh;
    }

    private static string Key(string? sessionId) => string.IsNullOrEmpty(sessionId) ? ProcessKey : sessionId;
}
