namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>
/// Submodule sync. The superproject and every initialized submodule move together: each submodule is pinned to the
/// superproject's branch, so a commit, push or merge on the superproject does the same to each submodule first, deepest
/// first. Every plan here is one sequence under one token.
/// </summary>
public sealed partial class SourceControlService
{
    /// <summary>True when the repo has an initialized submodule, so the sync planners apply to it.</summary>
    public async Task<bool> HasSyncedSubmodulesAsync(string repoPath, CancellationToken ct = default) =>
        (await SubmoduleStatusAsync(repoPath, ct)).Any(s => s.Branch is not null);

    /// <summary>The initialized submodules, deepest first. Throws unless every one of them is on branch.</summary>
    private async Task<IReadOnlyList<SubmoduleInfo>> RequireSubmodulesOnBranchAsync(string repoPath, string branch, CancellationToken ct, IReadOnlySet<string>? preparedPaths = null)
    {
        var initialized = (await SubmoduleStatusAsync(repoPath, ct))
            .Where(s => s.Branch is not null)
            .OrderByDescending(s => s.Path.Count(c => c == '/'))
            .ToList();
        // A submodule the merge prepares (see PrepareSubmodulesForMergeAsync) is on branch once its steps run.
        var off = initialized.Where(s => s.Branch != branch && (preparedPaths is null || !preparedPaths.Contains(s.Path)))
            .Select(s => $"{s.Path} ({s.Branch})").ToList();
        if (off.Count > 0)
        {
            throw new ArgumentException(Strings.Format("SyncSubmoduleNotOnBranch", branch, string.Join(", ", off)), nameof(branch));
        }

        return initialized;
    }

    private async Task<string> RequireRootBranchAsync(string repoPath, string? branch, CancellationToken ct)
    {
        var current = await CurrentBranchAsync(repoPath, ct) ?? throw new ArgumentException(Strings.Get("SyncNeedsBranch"), nameof(repoPath));
        if (branch is not null && branch != current)
        {
            throw new ArgumentException(Strings.Format("SyncRootBranchMismatch", current, branch), nameof(branch));
        }

        return current;
    }

    /// <summary>
    /// Commit everything at once: each submodule with changes, or whose child moved, is staged and committed with message,
    /// deepest first. Then the superproject stages the moved submodule pointers and commits with the same message.
    /// </summary>
    public async Task<PendingSequence> PlanSyncCommitAsync(string repoPath, string message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException(Strings.Get("CommitNeedsMessage"), nameof(message));
        }

        var branch = await RequireRootBranchAsync(repoPath, null, ct);
        var subs = await RequireSubmodulesOnBranchAsync(repoPath, branch, ct);
        var moved = (await MovedAnywhereAsync(repoPath, ct)).ToHashSet(StringComparer.Ordinal);

        var willCommit = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var sub in subs)
        {
            var childMoves = DirectChildren(sub, subs).Any(c => willCommit.GetValueOrDefault(c.Path) || moved.Contains(c.Path));
            willCommit[sub.Path] = sub.Dirty || childMoves;
        }

        var steps = new List<PendingWrite>();
        var committed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sub in subs.Where(s => willCommit[s.Path]))
        {
            var folder = Path.Combine(repoPath, sub.Path);
            var state = await ReadStateAsync(folder, ct);
            var overridden = await CheckRulesAsync(folder, "commit", null, ct);
            steps.Add(BuildPending(folder, "stage", ["."], null, null, overridden: false) with { PlannedState = state });
            steps.Add(BuildPending(folder, "commit", null, message, null, overridden));
            committed.Add(sub.Path);
        }

        var topLevel = subs.Where(s => !subs.Any(m => s.Path.StartsWith(m.Path + "/", StringComparison.Ordinal))).ToList();
        var pointers = topLevel.Where(s => committed.Contains(s.Path) || moved.Contains(s.Path)).Select(s => s.Path).ToList();
        if (pointers.Count > 0)
        {
            steps.Add(BuildPending(repoPath, "stage", pointers, null, null, overridden: false));
        }

        steps.Add(BuildPending(repoPath, "commit", null, message, null, await CheckRulesAsync(repoPath, "commit", null, ct)));
        return Store(steps);
    }

    /// <summary>
    /// Push the branch everywhere: each submodule pushes to the same-named branch on origin, deepest first, then the superproject
    /// pushes. Every submodule must already be on branch, and the superproject must be on it too.
    /// </summary>
    public async Task<PendingSequence> PlanSyncPushAsync(string repoPath, string? branch, CancellationToken ct = default)
    {
        var target = await RequireRootBranchAsync(repoPath, branch, ct);
        if (!RefName.IsValid(target))
        {
            throw new ArgumentException(Strings.Get("SyncNeedsBranch"), nameof(branch));
        }

        var subs = await RequireSubmodulesOnBranchAsync(repoPath, target, ct);
        var high = await _base.NeedsHighAsync(repoPath, "push", target, ct);
        var steps = new List<PendingWrite>();
        foreach (var sub in subs)
        {
            var folder = Path.Combine(repoPath, sub.Path);
            var subDivergence = await DivergenceAsync(folder, target, ct);
            if (subDivergence is { Ahead: 0, Behind: > 0 })
            {
                // Only behind: it has nothing to push, and git would reject the push.
                continue;
            }

            if (await BehindStepAsync(folder, subDivergence, commitsFirst: false, ct) is { } subSync)
            {
                steps.Add(subSync);
            }

            var overridden = await CheckRulesAsync(repoPath, "push", target, ct);
            steps.Add(BuildPending(folder, "push", null, null, target, overridden) with { RulesPath = repoPath, RequiresHigh = high });
        }

        var divergence = await DivergenceAsync(repoPath, target, ct);
        if (divergence is not { Ahead: 0, Behind: > 0 })
        {
            if (await BehindStepAsync(repoPath, divergence, commitsFirst: false, ct) is { } sync)
            {
                steps.Add(sync);
            }

            var rootOverridden = await CheckRulesAsync(repoPath, "push", target, ct);
            steps.Add(BuildPending(repoPath, "push", null, null, target, rootOverridden) with { RequiresHigh = high });
        }

        return steps.Count > 0
            ? Store(steps) with { Uncommitted = await UncommittedAsync(repoPath, ct) }
            : throw new ArgumentException(Strings.Get("PushNothingNew"), nameof(branch));
    }

    /// <summary>
    /// Merge mergeRef into the current branch everywhere: each submodule first merges its local mergeRef, when it has one, and the
    /// commit mergeRef records for it, deepest first, then the superproject merges. Every submodule must be on the superproject's
    /// branch. A submodule merge commit leaves a moved pointer, which a commit plan (PlanSyncCommitAsync) records.
    /// </summary>
    public async Task<PendingSequence> PlanSyncMergeAsync(string repoPath, string mergeRef, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(mergeRef) || !RefName.IsValid(mergeRef))
        {
            throw new ArgumentException(Strings.Get("MergeNeedsSource"), nameof(mergeRef));
        }

        var branch = await RequireRootBranchAsync(repoPath, null, ct);
        var prep = await PrepareSubmodulesForMergeAsync(repoPath, branch, mergeRef, ct);
        var subs = await RequireSubmodulesOnBranchAsync(repoPath, branch, ct, prep.Paths);
        var high = await _base.NeedsHighAsync(repoPath, "merge", branch, ct);
        var steps = new List<PendingWrite>(prep.Steps);
        foreach (var sub in subs)
        {
            var folder = Path.Combine(repoPath, sub.Path);
            var hasRef = (await git.RunAsync(folder, ["rev-parse", "--verify", "-q", $"refs/heads/{mergeRef}"], ct)).Ok;

            // The commit mergeRef records for the submodule, when it differs from ours. It may sit on a submodule branch of any name.
            var recorded = await PointerChangesAsync(repoPath, branch, mergeRef, sub.Path, ct)
                ? await git.RunAsync(repoPath, ["rev-parse", "--verify", "-q", $"{mergeRef}:{sub.Path}"], ct)
                : null;
            var target = recorded is { Ok: true } ? recorded.Output.Trim() : null;
            if (target is not null)
            {
                if (!(await git.RunAsync(folder, ["cat-file", "-e", $"{target}^{{commit}}"], ct)).Ok)
                {
                    throw new ArgumentException(Strings.Format("SyncSubmoduleMissingCommit", sub.Path, target, mergeRef), nameof(mergeRef));
                }

                if (await IsAncestorAsync(folder, target, "HEAD", ct)
                    || (hasRef && await IsAncestorAsync(folder, target, $"refs/heads/{mergeRef}", ct)))
                {
                    target = null;
                }
            }

            if (!hasRef && target is null)
            {
                continue;
            }

            var behind = prep.Paths.Contains(sub.Path) ? null : await BehindStepAsync(folder, null, ct);
            if (behind is not null)
            {
                steps.Add(behind);
            }

            var overridden = await CheckRulesAsync(repoPath, "merge", mergeRef, ct);
            if (hasRef)
            {
                steps.Add(BuildPending(folder, "merge", null, null, mergeRef, overridden));
            }

            if (target is null)
            {
                continue;
            }

            var merge = BuildPending(folder, "merge", null, null, target, overridden);

            // A fast-forward leaves the checkout at exactly the recorded commit, so the superproject stays clean.
            if (!hasRef && behind is null && await IsAncestorAsync(folder, "HEAD", target, ct))
            {
                merge = merge with { Arguments = ["merge", "--ff-only", target], Description = "git " + string.Join(" ", ["merge", "--ff-only", target]) };
            }

            steps.Add(merge);
        }

        if (await BehindStepAsync(repoPath, null, ct) is { } sync)
        {
            steps.Add(sync);
        }

        steps.Add(BuildPending(repoPath, "merge", null, null, mergeRef, await CheckRulesAsync(repoPath, "merge", mergeRef, ct)) with { RequiresHigh = high });
        return Store(steps);
    }

    /// <summary>True when the submodule pointer differs between branch and mergeRef; a missing pointer counts as a change.</summary>
    private async Task<bool> PointerChangesAsync(string repoPath, string branch, string mergeRef, string subPath, CancellationToken ct)
    {
        var from = await git.RunAsync(repoPath, ["rev-parse", "--verify", "-q", $"{branch}:{subPath}"], ct);
        var to = await git.RunAsync(repoPath, ["rev-parse", "--verify", "-q", $"{mergeRef}:{subPath}"], ct);
        return !from.Ok || !to.Ok || from.Output.Trim() != to.Output.Trim();
    }

    /// <summary>
    /// The steps a merge adds before its own, so each submodule it touches is on the base branch: one detached at its pin is
    /// switched to that branch when the branch is at the same commit. Anything else is left for the merge planner to refuse.
    /// </summary>
    private async Task<(IReadOnlySet<string> Paths, List<PendingWrite> Steps)> PrepareSubmodulesForMergeAsync(string repoPath, string branch, string mergeRef, CancellationToken ct)
    {
        var paths = new HashSet<string>();
        var steps = new List<PendingWrite>();
        var subs = (await SubmoduleStatusAsync(repoPath, ct))
            .Where(s => s.Branch is not null)
            .OrderByDescending(s => s.Path.Count(c => c == '/'));
        foreach (var sub in subs)
        {
            var folder = Path.Combine(repoPath, sub.Path);
            if (!await PointerChangesAsync(repoPath, branch, mergeRef, sub.Path, ct)
                && !(await git.RunAsync(folder, ["rev-parse", "--verify", "-q", $"refs/heads/{mergeRef}"], ct)).Ok)
            {
                continue;
            }

            var head = (await git.RunAsync(folder, ["rev-parse", "HEAD"], ct)).Output.Trim();
            var baseAtHead = (await git.RunAsync(folder, ["rev-parse", "--verify", "-q", $"refs/heads/{branch}"], ct)) is { Ok: true } baseRef
                && baseRef.Output.Trim() == head;
            if (sub.Branch == "HEAD" && baseAtHead)
            {
                steps.Add(BuildPending(folder, "switch", null, null, branch, false));
                paths.Add(sub.Path);
            }
        }

        return (paths, steps);
    }



    /// <summary>
    /// Pin every submodule to branch: switch it to the local branch when that is at the submodule's commit, or create the branch
    /// at its commit when it does not exist. A submodule with uncommitted changes, or a local branch at another commit, refuses.
    /// </summary>
    public async Task<PendingSequence> PlanSyncPinAsync(string repoPath, string? branch, CancellationToken ct = default)
    {
        var target = await RequireRootBranchAsync(repoPath, branch, ct);
        var steps = new List<PendingWrite>();
        foreach (var sub in (await SubmoduleStatusAsync(repoPath, ct)).Where(s => s.Branch is not null && s.Branch != target))
        {
            if (sub.Dirty)
            {
                throw new ArgumentException(Strings.Format("SyncSubmoduleDirty", sub.Path), nameof(branch));
            }

            var folder = Path.Combine(repoPath, sub.Path);
            var local = await git.RunAsync(folder, ["rev-parse", "--verify", "-q", $"refs/heads/{target}"], ct);
            if (local.Ok)
            {
                var head = (await git.RunAsync(folder, ["rev-parse", "HEAD"], ct)).Output.Trim();
                if (!string.Equals(head, local.Output.Trim(), StringComparison.Ordinal))
                {
                    throw new ArgumentException(Strings.Format("SyncBranchDiffers", sub.Path, target), nameof(branch));
                }

                steps.Add(BuildPending(folder, "switch", null, null, target, overridden: false));
            }
            else
            {
                steps.Add(BuildPending(folder, "create_branch", null, null, target, overridden: false));
            }
        }

        if (steps.Count == 0)
        {
            throw new ArgumentException(Strings.Get("SyncAlreadyPinned"), nameof(branch));
        }

        return Store(steps);
    }

    private PendingSequence Store(List<PendingWrite> steps)
    {
        var sequence = new PendingSequence(
            Token: Guid.NewGuid().ToString("N"),
            Steps: steps,
            Description: string.Join(" && ", steps.Select(s => s.Description)));
        _sequences[sequence.Token] = sequence;
        return sequence;
    }
}
