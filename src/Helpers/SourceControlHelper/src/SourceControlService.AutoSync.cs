namespace AiDevHelpers.Helpers.SourceControlHelper;

public sealed partial class SourceControlService
{
    /// <summary>Commits the checked-out branch and origin's copy of it do not share.</summary>
    private sealed record Divergence(string Branch, int Ahead, int Behind);

    /// <summary>
    /// How the checked-out branch differs from origin, when it is <paramref name="branch"/> (or branch is empty). It fetches that
    /// branch, which moves only the remote-tracking ref. Null when the branch is not checked out or has no copy on origin.
    /// </summary>
    private async Task<Divergence?> DivergenceAsync(string repoPath, string? branch, CancellationToken ct)
    {
        var current = await CurrentBranchAsync(repoPath, ct);
        if (current is null || current == "HEAD" || (!string.IsNullOrWhiteSpace(branch) && branch != current) || !RefName.IsValid(current))
        {
            return null;
        }

        if (!(await git.RunAsync(repoPath, ["fetch", "origin", current], ct)).Ok)
        {
            return null;
        }

        var counts = await git.RunAsync(repoPath, ["rev-list", "--left-right", "--count", "HEAD...refs/remotes/origin/" + current], ct);
        var parts = counts.Output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return counts.Ok && parts.Length == 2 && int.TryParse(parts[0], out var ahead) && int.TryParse(parts[1], out var behind)
            ? new Divergence(current, ahead, behind)
            : null;
    }

    /// <summary>
    /// The merge of origin's branch that must run before a push or a merge when the branch lacks commits origin has. A branch with
    /// no commits of its own is fast-forwarded, so no merge commit is made; <paramref name="commitsFirst"/> says an earlier step
    /// will give it one. Null when the branch is up to date or a rule refuses the merge; git then decides as before.
    /// </summary>
    private async Task<PendingWrite?> BehindStepAsync(string repoPath, Divergence? divergence, bool commitsFirst, CancellationToken ct)
    {
        if (divergence is not { Behind: > 0 })
        {
            return null;
        }

        try
        {
            var source = "origin/" + divergence.Branch;
            var overridden = await CheckRulesAsync(repoPath, "merge", source, ct);
            var high = await _base.NeedsHighAsync(repoPath, "merge", source, ct);
            var step = BuildPending(repoPath, "merge", null, null, source, overridden) with { AbortOnFailure = true, RequiresHigh = high };
            if (divergence.Ahead > 0 || commitsFirst)
            {
                return step;
            }

            string[] fastForward = ["merge", "--ff-only", source];
            return step with { Arguments = fastForward, Description = "git " + string.Join(" ", fastForward) };
        }
        catch (RuleRefusedException)
        {
            return null;
        }
    }

    private async Task<PendingWrite?> BehindStepAsync(string repoPath, string? branch, CancellationToken ct) =>
        await BehindStepAsync(repoPath, await DivergenceAsync(repoPath, branch, ct), commitsFirst: false, ct);
}
