namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>One submodule of a worktree. Depth counts path segments, so nested submodules have a larger depth.</summary>
public sealed record SubmoduleState(string Path, int Depth, bool Dirty, string? Branch = null, int Unpushed = 0, bool PointerMismatch = false, bool OnWorktreeBranch = false, bool NotCheckedOut = false, bool MovesBackwards = false);

/// <summary>State of one linked worktree: its branch, whether it is locked, detached, dirty, merged into the base branch, and its submodules.</summary>
public sealed record WorktreeScan(
    string Path,
    string? Branch,
    bool Detached,
    bool Locked,
    bool Dirty,
    bool MergedIntoWip,
    IReadOnlyList<SubmoduleState> Submodules,
    bool TopLevelDirty = false,
    string? Owner = null,
    bool OwnerActive = false,
    string? Head = null,
    bool Prunable = false);

/// <summary>The read-only cleanup scan. Changes nothing.</summary>
public sealed record CleanupScan(IReadOnlyList<WorktreeScan> Worktrees);

/// <summary>What a cleanup plan saw of its worktrees: each one's fingerprint at plan time, and the repo and base it was scanned from.</summary>
public sealed record CleanupSnapshot(string RepoPath, string BaseBranch, IReadOnlyDictionary<string, string> Fingerprints);

/// <summary>The git state of one worktree as a comparable string. Owner fields are left out: the owner check covers them.</summary>
public static class WorktreeFingerprint
{
    public static string Of(WorktreeScan w) =>
        string.Join('|', w.Branch ?? "", w.Detached, w.Locked, w.Dirty, w.TopLevelDirty, w.MergedIntoWip, w.Head ?? "", w.Prunable,
            string.Join(';', w.Submodules.OrderBy(s => s.Path, StringComparer.Ordinal).Select(s => $"{s.Path}:{s.Dirty}:{s.Branch ?? ""}:{s.Unpushed}:{s.PointerMismatch}:{s.OnWorktreeBranch}:{s.NotCheckedOut}:{s.MovesBackwards}")));
}

/// <summary>Reads worktree, branch and submodule state for the branch cleanup. Runs git read-only commands only.</summary>
public static class CleanupScanner
{
    public static async Task<CleanupScan> ScanAsync(IGitRunner git, string repoPath, string baseBranch = "wip", CancellationToken ct = default, WorktreeOwners? owners = null, string? chatId = null)
    {
        var listed = await git.RunAsync(repoPath, ["worktree", "list", "--porcelain"], ct);
        var worktrees = new List<WorktreeScan>();
        foreach (var block in ParseWorktreeBlocks(listed.Output))
        {
            var status = await git.RunAsync(block.Path, ["status", "--porcelain", "--ignore-submodules=none"], ct);
            var dirty = status.Output.Trim().Length > 0;

            var merged = false;
            if (block.Branch is not null)
            {
                var ancestor = await git.RunAsync(repoPath, ["merge-base", "--is-ancestor", block.Branch, baseBranch], ct);
                merged = ancestor.Ok;
            }

            var topLevel = await git.RunAsync(block.Path, ["status", "--porcelain", "--ignore-submodules=all"], ct);
            var topLevelDirty = topLevel.Output.Trim().Length > 0;

            var submodules = await SubmodulesAsync(git, block.Path, block.Branch, ct);
            var owner = owners?.OwnerOf(block.Path);
            var headRun = await git.RunAsync(block.Path, ["rev-parse", "HEAD"], ct);
            var head = headRun.Ok ? headRun.Output.Trim() : null;
            worktrees.Add(new WorktreeScan(block.Path, block.Branch, block.Detached, block.Locked, dirty, merged, submodules, topLevelDirty, owner, (owners?.IsActive(block.Path) ?? false) && owner != chatId, head, block.Prunable));
        }

        return new CleanupScan(worktrees);
    }

    private static async Task<IReadOnlyList<SubmoduleState>> SubmodulesAsync(IGitRunner git, string worktreePath, string? worktreeBranch, CancellationToken ct)
    {
        var listed = await git.RunAsync(worktreePath, ["submodule", "status", "--recursive"], ct);
        var found = new List<SubmoduleState>();
        foreach (var raw in listed.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // A leading "-" means the submodule is not initialized: there is no checkout to inspect.
            if (raw.StartsWith('-'))
            {
                continue;
            }

            var mismatch = raw.StartsWith('+');
            var parts = raw.TrimStart('+', 'U', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            var path = parts[1];
            var status = await git.RunAsync(Path.Combine(worktreePath, path), ["status", "--porcelain"], ct);
            var head = await git.RunAsync(Path.Combine(worktreePath, path), ["rev-parse", "--abbrev-ref", "HEAD"], ct);
            var branch = head.Ok && head.Output.Trim() is { Length: > 0 } name && !name.Contains('\n') ? name : null;
            var unpushedRun = await git.RunAsync(Path.Combine(worktreePath, path), ["rev-list", "--count", "HEAD", "--not", "--remotes"], ct);
            var unpushed = unpushedRun.Ok && int.TryParse(unpushedRun.Output.Trim(), out var count) ? count : 0;
            var notCheckedOut = await NotCheckedOutAsync(git, Path.Combine(worktreePath, path), status.Output, ct);
            found.Add(new SubmoduleState(path, path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length, status.Output.Trim().Length > 0, branch, unpushed, mismatch, worktreeBranch is not null && branch == worktreeBranch, notCheckedOut));
        }

        for (var i = 0; i < found.Count; i++)
        {
            var sub = found[i];
            var parent = found.Where(p => p.Dirty && sub.Path.StartsWith(p.Path + "/", StringComparison.Ordinal)).MaxBy(p => p.Path.Length);
            if (parent is not null && await MovesBackwardsAsync(git, worktreePath, parent.Path, sub.Path, ct))
            {
                found[i] = sub with { MovesBackwards = true };
            }
        }

        // Deepest first, so a submodule's own work is handled before the one that contains it.
        return found.OrderByDescending(s => s.Depth).ThenBy(s => s.Path, StringComparer.Ordinal).ToList();
    }

    // True when the commit the parent records is not an ancestor of the one checked out, so publishing would move the pointer back or sideways.
    private static async Task<bool> MovesBackwardsAsync(IGitRunner git, string worktreePath, string parentPath, string path, CancellationToken ct)
    {
        var folder = Path.Combine(worktreePath, path);
        var recorded = await git.RunAsync(Path.Combine(worktreePath, parentPath), ["rev-parse", "HEAD:" + path[(parentPath.Length + 1)..]], ct);
        var current = await git.RunAsync(folder, ["rev-parse", "HEAD"], ct);
        if (!recorded.Ok || !current.Ok || recorded.Output.Trim().Length == 0)
        {
            return false;
        }

        return !(await git.RunAsync(folder, ["merge-base", "--is-ancestor", recorded.Output.Trim(), current.Output.Trim()], ct)).Ok;
    }

    // True when every change is a deletion and no tracked file is left on disk, so committing would only delete the submodule.
    private static async Task<bool> NotCheckedOutAsync(IGitRunner git, string folder, string status, CancellationToken ct)
    {
        var changes = status.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (changes.Length == 0 || !changes.All(c => c.StartsWith('D')))
        {
            return false;
        }

        var tracked = await git.RunAsync(folder, ["ls-files"], ct);
        var deleted = await git.RunAsync(folder, ["ls-files", "--deleted"], ct);
        var gone = deleted.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        return tracked.Ok && deleted.Ok && tracked.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(gone.Contains);
    }

    private sealed record WorktreeBlock(string Path, string? Branch, bool Detached, bool Locked, bool Prunable);

    private static IEnumerable<WorktreeBlock> ParseWorktreeBlocks(string porcelain)
    {
        string? path = null;
        string? branch = null;
        var detached = false;
        var locked = false;
        var prunable = false;

        IEnumerable<WorktreeBlock> Flush()
        {
            if (path is not null)
            {
                yield return new WorktreeBlock(path, branch, detached, locked, prunable);
            }

            path = null;
            branch = null;
            detached = false;
            locked = false;
            prunable = false;
        }

        foreach (var line in porcelain.Split('\n'))
        {
            if (line.Length == 0)
            {
                foreach (var block in Flush())
                {
                    yield return block;
                }

                continue;
            }

            if (line.StartsWith("worktree ", StringComparison.Ordinal))
            {
                path = line["worktree ".Length..];
            }
            else if (line.StartsWith("branch refs/heads/", StringComparison.Ordinal))
            {
                branch = line["branch refs/heads/".Length..];
            }
            else if (line == "detached")
            {
                detached = true;
            }
            else if (line.StartsWith("prunable", StringComparison.Ordinal))
            {
                prunable = true;
            }
            else if (line.StartsWith("locked", StringComparison.Ordinal))
            {
                locked = true;
            }
        }

        foreach (var block in Flush())
        {
            yield return block;
        }
    }
}
