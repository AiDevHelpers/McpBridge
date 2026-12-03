namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>One git worktree of a repository. The first one listed is the main worktree.</summary>
public sealed record WorktreeInfo(string Path, string? Head, string? Branch, bool IsMain);

/// <summary>A file that differs from the base. Status is A (added or untracked), M, D or R.</summary>
public sealed record ChangedFile(string Status, string FullPath, string? OldFullPath);

/// <summary>The files a worktree has changed against its base: committed since the merge base, plus uncommitted and untracked.</summary>
public sealed record ChangeSet(string BaseRef, string? MergeBase, string? TopLevel, IReadOnlyList<ChangedFile> Files)
{
    public static ChangeSet Empty(string baseRef) => new(baseRef, null, null, []);
}

public enum SymbolChangeKind
{
    Added,
    Removed,
    Modified,
}

/// <summary>A symbol that was added, removed or modified against the base.</summary>
public sealed record SymbolChange(SymbolChangeKind Kind, string Key, string Name, string SymbolKind, string FilePath);

/// <summary>What ranking needs to know about changes: the base, the changed files, and the changed symbol keys.</summary>
public sealed record ChangeContext(string BaseRef, IReadOnlySet<string> ChangedFiles, IReadOnlyDictionary<string, SymbolChangeKind> ChangedKeys);
