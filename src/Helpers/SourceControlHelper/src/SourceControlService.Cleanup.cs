namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>What a cleanup plan produced: the token (null when nothing is left to run) and the refused worktrees with reasons.</summary>
public sealed record CleanupOutcome(PendingSequence? Sequence, IReadOnlyList<CleanupRefusal> Refusals);

public sealed partial class SourceControlService
{
    /// <summary>
    /// Plans the cleanup of the selected worktrees under one token. For each accepted worktree: publish its top-level dirty
    /// submodules, merge its branch into wip, remove the worktree, delete its branch. Nothing runs until ConfirmAsync.
    /// </summary>
    public async Task<CleanupOutcome> PlanCleanupAsync(string repoPath, IReadOnlyList<string> worktreePaths, string baseBranch = "wip", CancellationToken ct = default, string? chatId = null)
    {
        var scan = await CleanupScanner.ScanAsync(git, repoPath, baseBranch, ct, _owners, chatId);
        var refusals = new List<CleanupRefusal>();
        var selected = new List<string>();
        foreach (var path in worktreePaths)
        {
            var entry = Find(scan, path);
            if (entry is not null && PublishRefusal(entry) is { } reason)
            {
                refusals.Add(new CleanupRefusal(path, reason));
                continue;
            }

            selected.Add(path);
        }

        var plan = CleanupPlanner.Plan(scan, selected, baseBranch, repoPath);
        refusals.AddRange(plan.Refusals);

        var steps = new List<PendingWrite>();
        var synced = false;
        foreach (var target in plan.Actions.Where(a => a.Kind == CleanupKind.RemoveWorktree).Select(a => a.Target))
        {
            var entry = Find(scan, target)!;
            var tops = TopLevelPublishes(entry);
            foreach (var sub in tops)
            {
                steps.AddRange(await PublishStepsAsync(entry, sub, ct));
            }

            var merge = plan.Actions.Any(a => a.Kind == CleanupKind.MergeBranch && a.Target == entry.Branch);
            if (tops.Count > 0 || merge)
            {
                // The worktree's branch carries any new pointers, so merge it into wip before the removal and the delete.
                steps.Add(BuildPending(repoPath, "switch", null, null, baseBranch, await CheckRulesAsync(repoPath, "switch", baseBranch, ct)));
                // The base branch takes in origin's commits once, before the first work is merged into it.
                if (!synced && await BehindStepAsync(repoPath, baseBranch, ct) is { } sync)
                {
                    steps.Add(sync);
                }

                synced = true;
                steps.Add(BuildPending(repoPath, "merge", null, null, entry.Branch!, await CheckRulesAsync(repoPath, "merge", entry.Branch, ct)));
            }

            steps.Add(BuildPending(repoPath, "worktree_remove", null, null, null, await CheckRulesAsync(repoPath, "worktree_remove", null, ct), null, entry.Path, null));
            if (entry.Branch is not null)
            {
                steps.Add(BuildPending(repoPath, "delete_branch", null, null, entry.Branch, await CheckRulesAsync(repoPath, "delete_branch", entry.Branch, ct), null, null, baseBranch));
            }
        }

        if (steps.Count == 0)
        {
            return new CleanupOutcome(null, refusals);
        }

        // Remote submodule branches the token leaves behind: listed in the description, deleted only by a separate approved step.
        var leftovers = new List<string>();
        foreach (var entry in scan.Worktrees.Where(w => w.Branch is not null && selected.Contains(w.Path, StringComparer.OrdinalIgnoreCase)))
        {
            foreach (var sub in entry.Submodules)
            {
                var remote = await git.RunAsync(Path.Combine(entry.Path, sub.Path), ["ls-remote", "--heads", "origin", entry.Branch!], ct);
                if (remote.Ok && CleanupLeftovers.HasRemoteBranch(remote.Output, entry.Branch!))
                {
                    leftovers.Add(sub.Path + " " + entry.Branch);
                }
            }
        }

        var fingerprints = scan.Worktrees
            .Where(w => selected.Contains(w.Path, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(w => w.Path, WorktreeFingerprint.Of, StringComparer.OrdinalIgnoreCase);
        var sequence = new PendingSequence(
            Token: Guid.NewGuid().ToString("N"),
            Steps: steps,
            Description: string.Join(" && ", steps.Select(s => s.Description))
                + (leftovers.Count == 0 ? string.Empty : Strings.Format("CleanupLeftoverRemotes", string.Join(", ", leftovers))),
            WorktreePaths: plan.Actions.Where(a => a.Kind == CleanupKind.RemoveWorktree).Select(a => a.Target).ToList(),
            Snapshot: new CleanupSnapshot(repoPath, baseBranch, fingerprints));
        _sequences[sequence.Token] = sequence;
        return new CleanupOutcome(sequence, refusals);
    }

    /// <summary>The worktrees of a repo for branch cleanup, read-only. Owner activity is judged for the calling chat.</summary>
    public Task<CleanupScan> ScanCleanupAsync(string repoPath, string baseBranch = "wip", string? chatId = null, CancellationToken ct = default) =>
        CleanupScanner.ScanAsync(git, repoPath, baseBranch, ct, _owners, chatId);

    private static WorktreeScan? Find(CleanupScan scan, string path) =>
        scan.Worktrees.FirstOrDefault(w => string.Equals(w.Path, path, StringComparison.OrdinalIgnoreCase));

    // A submodule nested inside another submodule of the same worktree. Its parent must be published first, which is not supported yet.
    private static bool IsNested(WorktreeScan entry, SubmoduleState sub) =>
        entry.Submodules.Any(o => o.Path != sub.Path && sub.Path.StartsWith(o.Path + "/", StringComparison.Ordinal));

    private static IReadOnlyList<SubmoduleState> TopLevelPublishes(WorktreeScan entry) =>
        entry.Submodules.Where(s => s.Dirty && !IsNested(entry, s)).ToList();

    // Why a worktree's dirty submodules cannot be published, or null when they can.
    private static string? PublishRefusal(WorktreeScan entry)
    {
        if (entry.Submodules.FirstOrDefault(s => s.MovesBackwards) is { } back)
        {
            return Strings.Format("PublishBackwardsRefused", back.Path);
        }

        foreach (var sub in entry.Submodules.Where(s => s.Dirty))
        {
            if (IsNested(entry, sub))
            {
                return Strings.Format("PublishNestedRefused", sub.Path);
            }

            if (sub.NotCheckedOut)
            {
                return Strings.Format("PublishNotCheckedOutRefused", sub.Path);
            }

            if (sub.Branch is null or "HEAD")
            {
                return Strings.Format("PublishDetachedRefused", sub.Path);
            }

            if (sub.Branch is "main" or "dev")
            {
                return Strings.Format("PublishProtectedRefused", sub.Path, sub.Branch);
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<PendingWrite>> PublishStepsAsync(WorktreeScan entry, SubmoduleState sub, CancellationToken ct)
    {
        var folder = Path.Combine(entry.Path, sub.Path);
        var plan = SubmodulePublishPlanner.Plan(folder, entry.Path, sub.Branch!, sub.Path, Strings.Format("PublishCommitMessage", sub.Path));
        var pending = new List<PendingWrite>();
        foreach (var step in plan)
        {
            pending.Add(await ToPendingAsync(step, ct));
        }

        return pending;
    }

    // Maps one publish step onto the existing action it runs as, so rules, base checks and confirm apply to it as they do to any write.
    private async Task<PendingWrite> ToPendingAsync(PublishStep step, CancellationToken ct)
    {
        var a = step.Arguments;
        var (action, paths, message, branch) = a[0] switch
        {
            "add" => ("stage", (IReadOnlyList<string>?)(a[1] == "-A" ? ["."] : new[] { a[1] }), (string?)null, (string?)null),
            "commit" => ("commit", null, a[2], null),
            "switch" => ("switch", null, null, a[1]),
            "merge" => ("merge", null, null, a[^1]),
            "push" => ("push", null, null, a[2]),
            _ => throw new ArgumentException(Strings.Format("PublishUnknownStep", a[0]), nameof(step)),
        };
        var overridden = await CheckRulesAsync(step.Folder, action, branch, ct);
        return BuildPending(step.Folder, action, paths, message, branch, overridden);
    }
}
