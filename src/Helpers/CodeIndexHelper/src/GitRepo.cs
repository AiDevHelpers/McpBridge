namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>The few git reads the indexer needs. Every call returns null or nothing when the folder is not in a git work tree.</summary>
internal static class GitRepo
{
    public static string? Head(string folder) => Try(() => GitHistoryCaseBuilder.RunGit(folder, "rev-parse", "HEAD").Trim());

    public static string? TopLevel(string folder) => Try(() => Path.GetFullPath(GitHistoryCaseBuilder.RunGit(folder, "rev-parse", "--show-toplevel").Trim()));

    /// <summary>The work tree that holds this one as a submodule, or null when it is not a submodule.</summary>
    public static string? Superproject(string folder) =>
        Try(() => GitHistoryCaseBuilder.RunGit(folder, "rev-parse", "--show-superproject-working-tree").Trim()) is { Length: > 0 } path ? Path.GetFullPath(path) : null;

    /// <summary>Full paths of the files that differ between two commits, renames listed as a delete and an add.</summary>
    public static IReadOnlyList<string> ChangedFiles(string topLevel, string oldHead, string newHead)
    {
        var output = Try(() => GitHistoryCaseBuilder.RunGit(topLevel, "diff", "--name-only", "--no-renames", oldHead, newHead));
        return output is null
            ? []
            : output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => Path.GetFullPath(Path.Combine(topLevel, p))).ToList();
    }

    /// <summary>The worktrees of the repository that holds <paramref name="folder"/>; the main worktree is first.</summary>
    public static IReadOnlyList<WorktreeInfo> Worktrees(string folder)
    {
        var output = Try(() => GitHistoryCaseBuilder.RunGit(folder, "worktree", "list", "--porcelain"));
        if (output is null)
            return [];

        var result = new List<WorktreeInfo>();
        foreach (var block in output.Replace("\r", string.Empty).Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            string? path = null, head = null, branch = null;
            foreach (var line in block.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("worktree ", StringComparison.Ordinal))
                    path = Path.GetFullPath(line["worktree ".Length..]);
                else if (line.StartsWith("HEAD ", StringComparison.Ordinal))
                    head = line["HEAD ".Length..];
                else if (line.StartsWith("branch ", StringComparison.Ordinal))
                    branch = line["branch ".Length..].Replace("refs/heads/", string.Empty, StringComparison.Ordinal);
            }

            if (path is not null)
                result.Add(new WorktreeInfo(path, head, branch, result.Count == 0));
        }

        return result;
    }

    public static string? MainWorktree(string folder) => Worktrees(folder).FirstOrDefault()?.Path;

    public static bool RefExists(string folder, string reference) =>
        Try(() => GitHistoryCaseBuilder.RunGit(folder, "rev-parse", "--verify", "--quiet", reference + "^{commit}")) is not null;

    public static string? MergeBase(string topLevel, string baseRef) =>
        Try(() => GitHistoryCaseBuilder.RunGit(topLevel, "merge-base", baseRef, "HEAD").Trim());

    /// <summary>Status letter and repository-relative path for each file changed between the merge base and HEAD.</summary>
    public static IReadOnlyList<(string Status, string Path)> DiffNameStatus(string topLevel, string mergeBase)
    {
        var output = Try(() => GitHistoryCaseBuilder.RunGit(topLevel, "diff", "--name-status", "--no-renames", mergeBase, "HEAD"));
        return output is null
            ? []
            : output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(l => l.Split('\t'))
                .Where(p => p.Length == 2)
                .Select(p => (p[0][..1], p[1]))
                .ToList();
    }

    /// <summary>Uncommitted changes and untracked files, as a status letter and a repository-relative path.</summary>
    public static IReadOnlyList<(string Status, string Path)> StatusPorcelain(string topLevel)
    {
        var output = Try(() => GitHistoryCaseBuilder.RunGit(topLevel, "-c", "status.renames=false", "status", "--porcelain=v1", "--untracked-files=all"));
        if (output is null)
            return [];

        var result = new List<(string, string)>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length < 4)
                continue;

            var code = line[..2];
            var status = code == "??" || code.Contains('A') ? "A" : code.Contains('D') ? "D" : "M";
            result.Add((status, line[3..].Trim()));
        }

        return result;
    }

    /// <summary>A file as it was at a commit, or null when it did not exist there.</summary>
    public static string? Show(string topLevel, string revision, string relativePath) =>
        Try(() => GitHistoryCaseBuilder.RunGit(topLevel, "show", $"{revision}:{relativePath.Replace('\\', '/')}"));

    private static string? Try(Func<string> run)
    {
        try
        {
            return run();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }
}
