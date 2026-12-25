namespace AiDevHelpers.Helpers.SourceControlHelper;

public sealed partial class SourceControlService
{
    /// <summary>
    /// The merge of origin's branch that must run before a push or a merge, when the checked-out branch is <paramref name="branch"/>
    /// and lacks commits origin has. It fetches that branch, which moves only the remote-tracking ref. Null when the branch is up to
    /// date, is not checked out, has no copy on origin, or a rule refuses the merge; git then decides as before.
    /// </summary>
    private async Task<PendingWrite?> BehindStepAsync(string repoPath, string? branch, CancellationToken ct)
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

        var missing = await git.RunAsync(repoPath, ["rev-list", "--count", "refs/remotes/origin/" + current, "--not", "HEAD"], ct);
        if (!missing.Ok || !int.TryParse(missing.Output.Trim(), out var count) || count == 0)
        {
            return null;
        }

        try
        {
            var source = "origin/" + current;
            var overridden = await CheckRulesAsync(repoPath, "merge", source, ct);
            var high = await _base.NeedsHighAsync(repoPath, "merge", source, ct);
            return BuildPending(repoPath, "merge", null, null, source, overridden) with { AbortOnFailure = true, RequiresHigh = high };
        }
        catch (RuleRefusedException)
        {
            return null;
        }
    }
}
