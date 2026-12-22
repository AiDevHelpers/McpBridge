using System.Collections.Concurrent;

namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>
/// Which chat opened each worktree, and whether that chat is still active. A cleanup never removes a worktree whose owner is active,
/// and a chat that already has an open worktree needs a yes before it opens another.
/// </summary>
/// <param name="isLive">True while the chat with that session id is still running.</param>
public sealed class WorktreeOwners(Func<string, bool> isLive)
{
    private readonly ConcurrentDictionary<string, string> _owners = new(StringComparer.OrdinalIgnoreCase);

    public void Record(string worktreePath, string sessionId) => _owners[Key(worktreePath)] = sessionId;

    public void Forget(string worktreePath) => _owners.TryRemove(Key(worktreePath), out _);

    public string? OwnerOf(string worktreePath) => _owners.TryGetValue(Key(worktreePath), out var owner) ? owner : null;

    public bool IsActive(string worktreePath) => OwnerOf(worktreePath) is { } owner && isLive(owner);

    /// <summary>
    /// The path of the chat's open worktree that a new worktree_add would duplicate, or null when none is open or the person has approved another.
    /// An open worktree is one recorded for this chat whose folder still exists.
    /// </summary>
    public string? SecondWorktreeRefusal(string sessionId, bool approved, Func<string, bool> exists)
    {
        if (approved)
        {
            return null;
        }

        return _owners.FirstOrDefault(e => e.Value == sessionId && exists(e.Key)).Key;
    }

    private static string Key(string worktreePath) => Path.GetFullPath(worktreePath);
}
