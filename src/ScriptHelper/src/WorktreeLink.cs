namespace AiDevHelpers.ScriptHelper.Core;

/// <summary>
/// Decides, from files alone, whether a folder is a linked worktree of a given main repo. It never runs git: the broker is elevated and
/// a repo's git configuration can name programs. Nothing the worktree says about itself is believed on its own: its <c>.git</c> file names
/// an admin folder under the main repo's <c>.git\worktrees</c>, and that admin folder's <c>gitdir</c> file must name the worktree's
/// <c>.git</c> file back. A clone (its own .git folder), a submodule (<c>.git\modules</c>), and a path through a junction or symbolic
/// link are refused.
/// </summary>
public static class WorktreeLink
{
    /// <summary>The main repo root a linked worktree belongs to, or null with the reason it is not one.</summary>
    public static string? MainRootOf(string worktreeRoot, out string reason)
    {
        reason = string.Empty;
        string full;
        try
        {
            full = Path.GetFullPath(worktreeRoot).TrimEnd('\\');
        }
        catch (ArgumentException)
        {
            reason = "not a valid path";
            return null;
        }

        if (HasReparsePoint(full))
        {
            reason = "the folder or a parent is a junction or symbolic link";
            return null;
        }

        var gitFile = Path.Combine(full, ".git");
        if (!File.Exists(gitFile) || new FileInfo(gitFile).LinkTarget is not null)
        {
            reason = "no .git file: not a linked worktree";
            return null;
        }

        string text;
        try
        {
            text = File.ReadAllText(gitFile);
        }
        catch (IOException)
        {
            reason = ".git file cannot be read";
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            reason = ".git file cannot be read";
            return null;
        }

        const string prefix = "gitdir:";
        var line = text.Split('\n', 2)[0].Trim();
        if (!line.StartsWith(prefix, StringComparison.Ordinal))
        {
            reason = ".git file has no gitdir line";
            return null;
        }

        string admin;
        try
        {
            admin = Path.GetFullPath(line[prefix.Length..].Trim().Replace('/', '\\'), full).TrimEnd('\\');
        }
        catch (ArgumentException)
        {
            reason = "gitdir is not a valid path";
            return null;
        }

        // <main>\.git\worktrees\<name>: the parent folders must be exactly worktrees, then .git.
        var worktrees = Path.GetDirectoryName(admin);
        var gitDir = worktrees is null ? null : Path.GetDirectoryName(worktrees);
        var main = gitDir is null ? null : Path.GetDirectoryName(gitDir);
        if (main is null
            || !string.Equals(Path.GetFileName(worktrees), "worktrees", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFileName(gitDir), ".git", StringComparison.OrdinalIgnoreCase))
        {
            reason = "gitdir is not a linked-worktree folder of a main repo";
            return null;
        }

        if (!Directory.Exists(admin) || HasReparsePoint(admin))
        {
            reason = "the worktree admin folder is missing or is a link";
            return null;
        }

        // The main repo must agree: its admin folder names this worktree's .git file.
        string back;
        try
        {
            back = File.ReadAllText(Path.Combine(admin, "gitdir")).Split('\n', 2)[0].Trim();
        }
        catch (IOException)
        {
            reason = "the main repo does not name this folder as a worktree";
            return null;
        }

        string backFull;
        try
        {
            backFull = Path.GetFullPath(back.Replace('/', '\\'), admin);
        }
        catch (ArgumentException)
        {
            reason = "the main repo's worktree link is not a valid path";
            return null;
        }

        if (!string.Equals(backFull, Path.GetFullPath(gitFile), StringComparison.OrdinalIgnoreCase))
        {
            reason = "the main repo does not name this folder as a worktree";
            return null;
        }

        return main;
    }

    private static bool HasReparsePoint(string path)
    {
        for (var current = new DirectoryInfo(path); current is not null; current = current.Parent)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }
        }

        return false;
    }
}
