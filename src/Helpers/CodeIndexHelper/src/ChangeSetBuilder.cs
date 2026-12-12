namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Picks the base ref a worktree is compared with. The ref is a per-repository setting.</summary>
public static class BaseRefResolver
{
    private static readonly string[] Candidates = ["origin/HEAD", "main", "master", "wip"];

    /// <summary>The configured ref when it exists; with none configured, the first of origin/HEAD, main, master, wip that exists; else null.</summary>
    public static string? Resolve(string folder, string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
            return GitRepo.RefExists(folder, configured) ? configured : null;

        return Candidates.FirstOrDefault(c => GitRepo.RefExists(folder, c));
    }
}

/// <summary>What a worktree has changed against its base: committed since the merge base, uncommitted, and untracked.</summary>
public static class ChangeSetBuilder
{
    public static ChangeSet Build(string folder, string? configuredBaseRef)
    {
        var top = GitRepo.TopLevel(folder);
        var baseRef = BaseRefResolver.Resolve(folder, configuredBaseRef);
        if (top is null || baseRef is null)
            return ChangeSet.Empty(configuredBaseRef ?? string.Empty);

        var mergeBase = GitRepo.MergeBase(top, baseRef);
        var status = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (mergeBase is not null)
        {
            foreach (var (code, path) in GitRepo.DiffNameStatus(top, mergeBase))
                status[path] = code;
        }

        foreach (var (code, path) in GitRepo.StatusPorcelain(top))
        {
            // A file added since the base stays "added" however it is edited later; deleting it removes it from the set.
            if (status.TryGetValue(path, out var committed) && committed == "A")
            {
                if (code == "D")
                    status.Remove(path);

                continue;
            }

            status[path] = code;
        }

        var files = status
            .Select(p => new ChangedFile(p.Value, Path.GetFullPath(Path.Combine(top, p.Key)), null))
            .OrderBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new ChangeSet(baseRef, mergeBase, top, files);
    }

    /// <summary>The change set reduced to what ranking uses, or null when nothing changed or the folder has no base.</summary>
    public static ChangeContext? BuildContext(string folder, string? configuredBaseRef)
    {
        var set = Build(folder, configuredBaseRef);
        if (set.Files.Count == 0)
            return null;

        var keys = new Dictionary<string, SymbolChangeKind>(StringComparer.Ordinal);
        foreach (var change in SymbolDiff.Compute(set).Where(c => c.Kind != SymbolChangeKind.Removed))
            keys[change.Key] = change.Kind;

        return new ChangeContext(set.BaseRef, set.Files.Select(f => f.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase), keys);
    }
}
