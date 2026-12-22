namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>The kinds of step a cleanup token holds, in the order they run: submodule publishes, then worktree removals, then branch deletes.</summary>
public enum CleanupKind
{
    PublishSubmodule,
    RemoveWorktree,
    DeleteBranch,
}

/// <summary>One planned step. Depth is set only for PublishSubmodule, so deeper submodules run first.</summary>
public sealed record CleanupAction(CleanupKind Kind, string Target, int Depth = 0);

/// <summary>Why a selected worktree was left out of the plan.</summary>
public sealed record CleanupRefusal(string Target, string Reason);

/// <summary>The accepted steps in run order, and the refused worktrees with their reasons.</summary>
public sealed record CleanupPlanResult(IReadOnlyList<CleanupAction> Actions, IReadOnlyList<CleanupRefusal> Refusals);

/// <summary>Turns a scan and a selection of worktrees into an ordered plan. A worktree with any refusal is left out whole. Plans only; runs nothing.</summary>
public static class CleanupPlanner
{
    private static readonly string[] ProtectedBranches = ["wip", "main", "dev"];

    public static CleanupPlanResult Plan(CleanupScan scan, IReadOnlyList<string> selectedPaths, string baseBranch, string mainCheckoutPath)
    {
        var refusals = new List<CleanupRefusal>();
        var publishes = new List<CleanupAction>();
        var removals = new List<CleanupAction>();
        var deletes = new List<CleanupAction>();

        foreach (var path in selectedPaths)
        {
            var entry = scan.Worktrees.FirstOrDefault(w => string.Equals(w.Path, path, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                refusals.Add(new CleanupRefusal(path, Strings.Get("CleanupNotLinked")));
                continue;
            }

            var reasons = Reasons(entry, mainCheckoutPath, baseBranch).ToList();
            if (reasons.Count > 0)
            {
                refusals.AddRange(reasons.Select(r => new CleanupRefusal(path, r)));
                continue;
            }

            publishes.AddRange(entry.Submodules.Where(s => s.Dirty).Select(s => new CleanupAction(CleanupKind.PublishSubmodule, s.Path, s.Depth)));
            removals.Add(new CleanupAction(CleanupKind.RemoveWorktree, entry.Path));
            if (entry.Branch is not null)
            {
                deletes.Add(new CleanupAction(CleanupKind.DeleteBranch, entry.Branch));
            }
        }

        var actions = publishes.OrderByDescending(a => a.Depth).ThenBy(a => a.Target, StringComparer.Ordinal)
            .Concat(removals)
            .Concat(deletes)
            .ToList();
        return new CleanupPlanResult(actions, refusals);
    }

    private static IEnumerable<string> Reasons(WorktreeScan entry, string mainCheckoutPath, string baseBranch)
    {
        if (string.Equals(entry.Path, mainCheckoutPath, StringComparison.OrdinalIgnoreCase))
        {
            yield return Strings.Get("CleanupMainCheckout");
        }

        if (entry.Locked)
        {
            yield return Strings.Get("CleanupLocked");
        }

        if (entry.Detached)
        {
            yield return Strings.Get("CleanupDetached");
        }

        if (entry.Prunable)
        {
            yield return Strings.Get("CleanupPrunable");
        }

        foreach (var sub in entry.Submodules.Where(s => s.Unpushed > 0))
        {
            yield return Strings.Format("CleanupUnpushedSubmodule", sub.Path, sub.Unpushed);
        }

        if (entry.TopLevelDirty)
        {
            yield return Strings.Get("CleanupTopLevelDirty");
        }

        if (entry.OwnerActive)
        {
            yield return Strings.Format("CleanupOwnerActive", entry.Owner);
        }

        if (entry.Branch is not null && (entry.Branch == baseBranch || ProtectedBranches.Contains(entry.Branch, StringComparer.Ordinal)))
        {
            yield return Strings.Format("CleanupProtectedBranch", entry.Branch);
        }

        // A worktree with dirty submodules is merged into wip by its publish chain, so it need not be merged yet.
        if (entry.Branch is not null && !entry.MergedIntoWip && !entry.Submodules.Any(s => s.Dirty))
        {
            yield return Strings.Format("CleanupNotMerged", entry.Branch);
        }
    }
}
