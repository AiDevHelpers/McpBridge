namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>
/// The base of a repo is its main worktree, the first entry git lists. Changing which branch the base folder is on asks at High,
/// so the folder a chat opened on stays where it is unless a person says otherwise. This does not read the rules file: a repo with
/// no rules still has a base.
/// </summary>
internal sealed class BasePolicy(IGitRunner git)
{
    private const string HeadsPrefix = "refs/heads/";

    /// <summary>The main worktree: its folder, its branch (null for a bare repo or a detached HEAD), and every worktree folder git lists.</summary>
    internal sealed record BaseInfo(string Folder, string? Branch, IReadOnlyList<string> Worktrees);

    /// <summary>True when the write would change the branch of the base folder: a switch to another branch, or a new branch, run from the base.</summary>
    public async Task<bool> NeedsHighAsync(string repoPath, string action, string? branch, CancellationToken ct)
    {
        if (action is not ("switch" or "create_branch"))
        {
            return false;
        }

        var info = await ReadAsync(repoPath, ct);
        if (info is null || !IsBase(info, repoPath))
        {
            return false;
        }

        return !(action == "switch" && info.Branch is not null && string.Equals(info.Branch, branch, StringComparison.Ordinal));
    }

    public async Task<BaseInfo?> ReadAsync(string repoPath, CancellationToken ct)
    {
        var listed = await git.RunAsync(repoPath, ["worktree", "list", "--porcelain"], ct);
        if (!listed.Ok)
        {
            return null;
        }

        var entries = new List<(string Folder, string? Branch)>();
        string? folder = null;
        string? branch = null;
        foreach (var raw in listed.Output.Split('\n').Append(string.Empty))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("worktree ", StringComparison.Ordinal))
            {
                folder = Normalize(line["worktree ".Length..]);
                branch = null;
            }
            else if (line.StartsWith("branch ", StringComparison.Ordinal))
            {
                var reference = line["branch ".Length..];
                branch = reference.StartsWith(HeadsPrefix, StringComparison.Ordinal) ? reference[HeadsPrefix.Length..] : reference;
            }
            else if (line.Length == 0 && folder is not null)
            {
                entries.Add((folder, branch));
                folder = null;
            }
        }

        return entries.Count == 0 ? null : new BaseInfo(entries[0].Folder, entries[0].Branch, [.. entries.Select(e => e.Folder)]);
    }

    // The folder belongs to the deepest listed worktree that holds it; it is the base when that is the first entry.
    private static bool IsBase(BaseInfo info, string repoPath)
    {
        var path = Normalize(repoPath);
        var owner = info.Worktrees
            .Where(w => path.Equals(w, StringComparison.OrdinalIgnoreCase) || path.StartsWith(w + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(w => w.Length)
            .FirstOrDefault();
        return owner is not null && owner.Equals(info.Folder, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');
}
