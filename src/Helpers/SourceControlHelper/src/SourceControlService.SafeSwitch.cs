using System.Collections.Concurrent;
using System.Text;

namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>Closes what an IDE has open in a folder before git changes its files, and reopens it afterwards.</summary>
public interface IIdeCloser
{
    Task<IdeClosed> CloseAsync(string folder, CancellationToken ct);
}

/// <summary>The result of a close. Error is set when an IDE would not close. Reopen returns null, or why it could not reopen.</summary>
public sealed record IdeClosed(string? Error, Func<CancellationToken, Task<string?>> Reopen, IReadOnlyList<string>? Unlisted = null);

/// <summary>A safe branch switch waiting for approval.</summary>
public sealed record PendingSwitch(string Token, string RepoPath, string MainPath, string Branch, string Target, string MainBranch, string Description, bool RequiresHigh, RepoState PlannedState);

public sealed partial class SourceControlService
{
    private readonly ConcurrentDictionary<string, PendingSwitch> _switches = new();

    /// <summary>
    /// Plans a switch of repoPath to target that loses nothing. Confirm closes the IDE, commits changed files, merges the branch
    /// into the main checkout's branch, switches, merges that branch into the target when it lacks it, and reopens the IDE.
    /// </summary>
    public async Task<PendingSwitch> PlanSafeSwitchAsync(string repoPath, string target, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(target) || !RefName.IsValid(target))
        {
            throw new ArgumentException(Strings.Get("SafeSwitchNeedsTarget"), nameof(target));
        }

        var current = await CurrentBranchAsync(repoPath, ct);
        if (current is null || current == "HEAD")
        {
            throw new ArgumentException(Strings.Get("SyncNeedsBranch"), nameof(repoPath));
        }

        if (current == target)
        {
            throw new ArgumentException(Strings.Format("SafeSwitchAlreadyOn", target), nameof(target));
        }

        if (!(await git.RunAsync(repoPath, ["rev-parse", "--verify", "-q", "refs/heads/" + target], ct)).Ok)
        {
            throw new ArgumentException(Strings.Format("SafeSwitchNoBranch", target), nameof(target));
        }

        var worktrees = await ReadWorktreeBranchesAsync(repoPath, ct);
        if (worktrees.Count == 0 || worktrees[0].Branch is not { } mainBranch)
        {
            throw new ArgumentException(Strings.Get("SafeSwitchMainDetached"), nameof(repoPath));
        }

        var mainPath = worktrees[0].Path;
        if (worktrees.FirstOrDefault(w => w.Branch == target) is { Path: { } held })
        {
            throw new ArgumentException(Strings.Format("SafeSwitchTargetCheckedOut", target, held), nameof(target));
        }

        await RequireCleanSubmodulesAsync(repoPath, ct);
        var isMain = SamePath(repoPath, mainPath);
        if (!isMain)
        {
            await RequireCleanTreeAsync(mainPath, ct);
        }

        await CheckRulesAsync(repoPath, "commit", null, ct);
        await CheckRulesAsync(repoPath, "switch", target, ct);
        var high = await _base.NeedsHighAsync(repoPath, "switch", target, ct)
            || (!isMain && await _base.NeedsHighAsync(mainPath, "merge", current, ct));
        var pending = new PendingSwitch(Guid.NewGuid().ToString("N"), repoPath, mainPath, current, target, mainBranch,
            Strings.Format("SafeSwitchPlan", current, mainBranch, target), high, await ReadStateAsync(repoPath, ct));
        _switches[pending.Token] = pending;
        return pending;
    }

    private async Task<GitResult> RunSafeSwitchAsync(PendingSwitch plan, CancellationToken ct)
    {
        if (await ReadStateAsync(plan.RepoPath, ct) != plan.PlannedState)
        {
            return new GitResult(false, -1, Strings.Get("HeadMovedBeforeConfirm"));
        }

        var closed = ide is null ? null : await ide.CloseAsync(plan.RepoPath, ct);
        var log = new StringBuilder();
        var ok = false;
        try
        {
            if (closed?.Unlisted is { Count: > 0 } unlisted)
            {
                log.Append(Strings.Format("SafeSwitchIdeUnlisted", string.Join(", ", unlisted))).Append('\n');
            }
            else if (closed?.Error is { } error)
            {
                log.Append(Strings.Format("SafeSwitchIdeNotClosed", error)).Append('\n');
            }
            else
            {
                ok = await SwitchStepsAsync(plan, log, ct);
            }
        }
        finally
        {
            // Whatever happened, the person gets their solution back.
            if (closed is not null && await closed.Reopen(CancellationToken.None) is { } notReopened)
            {
                log.Append(Strings.Format("SafeSwitchNotReopened", notReopened)).Append('\n');
            }
        }

        return new GitResult(ok, ok ? 0 : -1, log.ToString());
    }

    // The changed files are read here, after the close, so documents the IDE saved on closing are committed too.
    private async Task<bool> SwitchStepsAsync(PendingSwitch plan, StringBuilder log, CancellationToken ct)
    {
        var repo = plan.RepoPath;
        var status = await git.RunAsync(repo, ["status", "--porcelain"], ct);
        if (!status.Ok)
        {
            log.Append(status.Output);
            return false;
        }

        if (status.Output.Trim().Length > 0)
        {
            var message = Strings.Format("SafeSwitchCommit", plan.Target);
            if (!await StepAsync(repo, "stage", ["."], null, null, log, ct) || !await StepAsync(repo, "commit", null, message, null, log, ct))
            {
                return false;
            }
        }

        if (plan.Branch != plan.MainBranch && !await IsAncestorAsync(repo, plan.Branch, plan.MainBranch, ct)
            && !await StepAsync(plan.MainPath, "merge", null, null, plan.Branch, log, ct))
        {
            return false;
        }

        if (!await StepAsync(repo, "switch", null, null, plan.Target, log, ct) || !await UpdateSubmodulesAsync(repo, log, ct))
        {
            return false;
        }

        if (await IsAncestorAsync(repo, plan.MainBranch, "HEAD", ct))
        {
            return true;
        }

        return await StepAsync(repo, "merge", null, null, plan.MainBranch, log, ct) && await UpdateSubmodulesAsync(repo, log, ct);
    }

    private async Task<bool> StepAsync(string repo, string action, IReadOnlyList<string>? paths, string? message, string? branch, StringBuilder log, CancellationToken ct)
    {
        PendingWrite step;
        try
        {
            step = BuildPending(repo, action, paths, message, branch, await CheckRulesAsync(repo, action, branch, ct));
        }
        catch (RuleRefusedException refused)
        {
            log.Append(refused.Message).Append('\n');
            return false;
        }

        if (action == "merge")
        {
            // A branch with nothing of its own is fast-forwarded. A failed merge is aborted, so nothing is left half done.
            var behindOnly = await IsAncestorAsync(repo, "HEAD", branch!, ct);
            string[] arguments = behindOnly ? ["merge", "--ff-only", branch!] : [.. step.Arguments];
            step = step with { Arguments = arguments, Description = "git " + string.Join(" ", arguments), AbortOnFailure = true };
        }

        log.Append("$ ").Append(step.Description).Append('\n');
        var result = await RunWriteAsync(step, ct);
        log.Append(result.Output);
        return result.Ok;
    }

    private async Task<bool> UpdateSubmodulesAsync(string repo, StringBuilder log, CancellationToken ct)
    {
        var result = await git.RunAsync(repo, ["submodule", "update", "--init", "--recursive"], ct);
        log.Append(result.Output);
        return result.Ok;
    }

    // Work inside a submodule would be left behind by the commit, so it has to be committed there first.
    private async Task RequireCleanSubmodulesAsync(string repoPath, CancellationToken ct)
    {
        var inside = await git.RunAsync(repoPath, ["submodule", "foreach", "--recursive", "--quiet", "git status --porcelain"], ct);
        if (!inside.Ok || inside.Output.Trim().Length > 0)
        {
            throw new ArgumentException(Strings.Format("SafeSwitchDirtySubmodules", inside.Output.Trim()), nameof(repoPath));
        }
    }

    // Each worktree and the branch it is on (null when detached). git lists the main checkout first.
    private async Task<List<(string Path, string? Branch)>> ReadWorktreeBranchesAsync(string repoPath, CancellationToken ct)
    {
        var list = await git.RunAsync(repoPath, ["worktree", "list", "--porcelain"], ct);
        var found = new List<(string Path, string? Branch)>();
        foreach (var line in list.Ok ? list.Output.Split('\n') : [])
        {
            var text = line.TrimEnd('\r');
            if (text.StartsWith("worktree ", StringComparison.Ordinal))
            {
                found.Add((Path.GetFullPath(text[9..]), null));
            }
            else if (found.Count > 0 && text.StartsWith("branch refs/heads/", StringComparison.Ordinal))
            {
                found[^1] = (found[^1].Path, text[18..]);
            }
        }

        return found;
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), StringComparison.OrdinalIgnoreCase);
}
