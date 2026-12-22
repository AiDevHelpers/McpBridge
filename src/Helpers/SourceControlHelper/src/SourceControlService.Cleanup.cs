namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>What a cleanup plan produced: the token (null when nothing is left to run) and the refused worktrees with reasons.</summary>
public sealed record CleanupOutcome(PendingSequence? Sequence, IReadOnlyList<CleanupRefusal> Refusals);

public sealed partial class SourceControlService
{
    /// <summary>
    /// Plans the cleanup of the selected worktrees under one token: each removal, then its branch delete. A worktree with
    /// uncommitted submodule work is refused for now, since the publish step is not wired yet. Nothing runs until ConfirmAsync.
    /// </summary>
    public async Task<CleanupOutcome> PlanCleanupAsync(string repoPath, IReadOnlyList<string> worktreePaths, string baseBranch = "wip", CancellationToken ct = default)
    {
        var scan = await CleanupScanner.ScanAsync(git, repoPath, baseBranch, ct);
        var refusals = new List<CleanupRefusal>();
        var selected = new List<string>();
        foreach (var path in worktreePaths)
        {
            var entry = scan.Worktrees.FirstOrDefault(w => string.Equals(w.Path, path, StringComparison.OrdinalIgnoreCase));
            if (entry is not null && entry.Submodules.Any(s => s.Dirty))
            {
                refusals.Add(new CleanupRefusal(path, "has uncommitted submodule work; the publish step is not wired yet"));
                continue;
            }

            selected.Add(path);
        }

        var plan = CleanupPlanner.Plan(scan, selected, baseBranch, repoPath);
        refusals.AddRange(plan.Refusals);

        var steps = new List<PendingWrite>();
        foreach (var action in plan.Actions)
        {
            switch (action.Kind)
            {
                case CleanupKind.RemoveWorktree:
                    var removeOverridden = await CheckRulesAsync(repoPath, "worktree_remove", null, ct);
                    steps.Add(BuildPending(repoPath, "worktree_remove", null, null, null, removeOverridden, null, action.Target, null));
                    break;
                case CleanupKind.DeleteBranch:
                    var deleteOverridden = await CheckRulesAsync(repoPath, "delete_branch", action.Target, ct);
                    steps.Add(BuildPending(repoPath, "delete_branch", null, null, action.Target, deleteOverridden, null, null, baseBranch));
                    break;
                default:
                    // Publish steps are refused above and never reach the plan.
                    break;
            }
        }

        if (steps.Count == 0)
        {
            return new CleanupOutcome(null, refusals);
        }

        var sequence = new PendingSequence(
            Token: Guid.NewGuid().ToString("N"),
            Steps: steps,
            Description: string.Join(" && ", steps.Select(s => s.Description)));
        _sequences[sequence.Token] = sequence;
        return new CleanupOutcome(sequence, refusals);
    }
}
