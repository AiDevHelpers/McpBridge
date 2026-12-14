namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>Where a new worktree goes: one folder per branch under the configured root.</summary>
public static class WorktreePaths
{
    /// <summary>The repo's <c>worktreeRoot</c> wins over the machine setting. Null when neither is set.</summary>
    public static string? Root(string? repoRoot, string? machineRoot) =>
        !string.IsNullOrWhiteSpace(repoRoot) ? repoRoot : !string.IsNullOrWhiteSpace(machineRoot) ? machineRoot : null;

    /// <summary>The folder for a branch: its name with each slash turned into a dash, directly under the root.</summary>
    public static string Folder(string root, string branch)
    {
        var name = branch?.Trim().Replace('/', '-').Replace('\\', '-') ?? string.Empty;
        if (name.Length == 0 || name.StartsWith('.') || name.Contains("..", StringComparison.Ordinal) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException(Strings.Get("WorktreeBranchNotAFolder"), nameof(branch));
        }

        var folder = Path.GetFullPath(Path.Combine(root, name));
        return IsUnder(root, folder) ? folder : throw new ArgumentException(Strings.Format("WorktreeOutsideRoot", root), nameof(branch));
    }

    /// <summary>True when the path is a folder inside the root. Whole folders only, so F:\wt2 is not under F:\wt. Case is ignored.</summary>
    public static bool IsUnder(string root, string path)
    {
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);
        return full.Length > rootFull.Length && full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase);
    }
}
