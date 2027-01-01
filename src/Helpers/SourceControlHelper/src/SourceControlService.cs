using System.Collections.Concurrent;
using AiDevHelpers.Common;
using AiDevHelpers.Common.Processes;
using System.Text;

namespace AiDevHelpers.Helpers.SourceControlHelper;

/// <summary>Runs git. Injected so tests can see the exact arguments.</summary>
public interface IGitRunner
{
    Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default);
}

/// <summary>Result of one git call: exit code and combined stdout and stderr.</summary>
public sealed record GitResult(bool Ok, int ExitCode, string Output, string? Stdout = null, string? Stderr = null);

/// <summary>HEAD commit and branch name of a repo at one moment. Null when git cannot say (for example an unborn HEAD).</summary>
public sealed record RepoState(string? Head, string? Branch);

/// <summary>One submodule. Branch is null when it is not initialized; Unpushed counts commits no remote has.</summary>
public sealed record SubmoduleInfo(string Path, string Commit, string? Branch, bool Dirty, int Unpushed);

/// <summary>A write waiting for approval. Nothing runs until <see cref="SourceControlService.ConfirmAsync"/> is called with its token.</summary>
/// <param name="PlannedState">The repo state at plan time, for HEAD-sensitive actions. Null when the write is not guarded.</param>
public sealed record PendingWrite(
    string Token,
    string Action,
    string Description,
    IReadOnlyList<string> Arguments,
    string RepoPath,
    string? Branch = null,
    bool Overridden = false,
    RepoState? PlannedState = null,
    string? MergedInto = null)
{
    /// <summary>Submodules of a worktree whose checked-out commit differs from the pointer the superproject records. Confirm commits those pointers first.</summary>
    public IReadOnlyList<string> PointerSync { get; init; } = [];

    /// <summary>The repo whose rules apply to this write. Null means RepoPath. A submodule push sets it to the superproject.</summary>
    public string? RulesPath { get; init; }

    /// <summary>Steps that run before this one under the same token: the merge of origin's branch when the branch is behind.</summary>
    public IReadOnlyList<PendingWrite> Preceding { get; init; } = [];

    /// <summary>A merge that fails is aborted, so the tree is left as it was.</summary>
    public bool AbortOnFailure { get; init; }

    /// <summary>A commit that must be on origin/Branch before this step runs (the superproject pointer step of a submodule push).</summary>
    public PointerOnOrigin? OnOrigin { get; init; }

    /// <summary>Set at plan time when the write changes the branch of the repo's base folder. Confirm asks at High for it.</summary>
    public bool RequiresHigh { get; init; }

    /// <summary>Steps that run after this one under the same token: the superproject pointer stage and commit for a submodule commit or merge.</summary>
    public IReadOnlyList<PendingWrite> Followers { get; init; } = [];

    /// <summary>The folder a worktree_add creates, full path. Null for other actions. Confirm reads it, not the argument list, since a start ref can follow it.</summary>
    public string? WorktreePath { get; init; }

    /// <summary>Files with uncommitted edits that a push leaves behind. Empty for other actions, and for a sequence that commits first.</summary>
    public IReadOnlyList<string> Uncommitted { get; init; } = [];
}

/// <summary>The submodule commit a pointer step records, the folder it lives in, and the branch it must be on origin for.</summary>
public sealed record PointerOnOrigin(string Folder, string Commit, string Branch);

/// <summary>Several writes planned under one token. They run in order at confirm and the first failure stops the rest.</summary>
/// <param name="PlannedState">The state at plan time when any step is HEAD-sensitive. Checked once, before the first step.</param>
/// <param name="WorktreePaths">The worktrees the sequence removes; confirm refuses when one of their owning chats is active. Null when none.</param>
public sealed record PendingSequence(string Token, IReadOnlyList<PendingWrite> Steps, string Description, RepoState? PlannedState = null, IReadOnlyList<string>? WorktreePaths = null, CleanupSnapshot? Snapshot = null)
{
    /// <summary>Files with uncommitted edits that a push leaves behind. Empty for other actions, and for a sequence that commits first.</summary>
    public IReadOnlyList<string> Uncommitted { get; init; } = [];
}

/// <summary>
/// Runs an approved write in an open VS Code window. Returns null when no VS Code window has the folder open, so the write
/// runs through git.exe. Once a window has taken the write, its result is final: the caller never falls back to git.exe.
/// </summary>
public interface IVsCodeWriteRouter
{
    Task<GitResult?> TryRunAsync(string repoPath, string vsCodeAction, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct);
}

/// <summary>
/// Git status and diff run at once. Every write (stage, commit, pull, push, branch, switch, stash) is two-step:
/// Plan returns the exact git command and a token, and Confirm runs it once (D7, as in the extension Add flow).
/// Visual Studio has no public git write API, so this runs git.exe for both IDEs (see the plan's Phase 2 spike).
/// </summary>
public sealed partial class SourceControlService(IGitRunner git, IRepoRulesSource? rules = null, IVsCodeWriteRouter? vsCode = null, Func<string?>? machineWorktreeRoot = null, WorktreeOwners? owners = null, IIdeCloser? ide = null)
{
    private readonly WorktreeOwners? _owners = owners;
    private readonly ConcurrentDictionary<string, PendingWrite> _pending = new();
    private readonly ConcurrentDictionary<string, PendingSequence> _sequences = new();
    private readonly BasePolicy _base = new(git);

    public static readonly IReadOnlyList<string> WriteActions =
        ["stage", "commit", "pull", "fetch", "push", "create_branch", "delete_branch", "switch", "stash_push", "stash_pop", "stash_apply", "merge", "merge_abort", "worktree_add", "worktree_remove", "reset"];

    public async Task<GitStatusResult> StatusAsync(string repoPath, CancellationToken ct = default)
    {
        var result = await git.RunAsync(repoPath, ["status", "--porcelain=v1", "--branch"], ct);
        if (result.Ok)
        {
            return GitStatusParser.Parse(result.Output);
        }

        var error = string.IsNullOrWhiteSpace(result.Output) ? Strings.Format("GitFailedSilently", result.ExitCode) : result.Output;
        return new GitStatusResult(null, null, 0, 0, [], error);
    }

    /// <summary>Per-file stats, totals and the raw diff. A path must stay inside the repo: absolute, rooted or "..". paths are refused before git runs.</summary>
    public async Task<DiffSummary> SummarizeDiffAsync(string repoPath, bool staged = false, string? path = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(path) && !IsInsideRepo(path))
        {
            return DiffSummary.Failed(Strings.Get("DiffPathOutside"));
        }

        var numstat = await git.RunAsync(repoPath, DiffArgs(staged, path, "--numstat"), ct);
        if (!numstat.Ok)
        {
            return DiffSummary.Failed(GitFailure(numstat));
        }

        var raw = await git.RunAsync(repoPath, DiffArgs(staged, path), ct);
        if (!raw.Ok)
        {
            return DiffSummary.Failed(GitFailure(raw));
        }

        var files = DiffStatParser.Parse(numstat.Output);
        return new DiffSummary(true, null, files, files.Sum(f => f.Added), files.Sum(f => f.Deleted), raw.Output);
    }

    private static IReadOnlyList<string> DiffArgs(bool staged, string? path, params string[] extra)
    {
        var args = new List<string> { "diff" };
        args.AddRange(extra);
        if (staged)
        {
            args.Add("--cached");
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            args.Add("--");
            args.Add(path);
        }

        return args;
    }

    private static bool IsInsideRepo(string path) =>
        !path.StartsWith('-') && !Path.IsPathRooted(path) && !path.Split('/', '\\').Contains("..");

    private static string GitFailure(GitResult result) =>
        string.IsNullOrWhiteSpace(result.Output) ? Strings.Format("GitFailedSilently", result.ExitCode) : result.Output;

    public Task<GitResult> DiffAsync(string repoPath, bool staged, string? path = null, CancellationToken ct = default)
    {
        var args = new List<string> { "diff" };
        if (staged)
        {
            args.Add("--cached");
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            args.Add("--");
            args.Add(path);
        }

        return git.RunAsync(repoPath, args, ct);
    }

    /// <summary>
    /// Plans a write and checks it against the repo's rules first, so a refused write never gets a token. A refusal records a request
    /// the person can grant in a console (<c>scripthelper rules override</c>); the next matching plan then uses that waiver once. With no
    /// rules source, or no rules, it plans like <see cref="Plan"/>.
    /// </summary>
    public async Task<PendingWrite> PlanAsync(
        string repoPath,
        string action,
        IReadOnlyList<string>? paths = null,
        string? message = null,
        string? branch = null,
        CancellationToken ct = default,
        string? pushRef = null,
        string? path = null,
        string? mergedInto = null,
        string? from = null,
        bool ffOnly = false,
        bool force = false)
    {
        if (force && action != "worktree_remove")
        {
            throw new ArgumentException(Strings.Get("ForceNeedsWorktreeRemove"), nameof(force));
        }

        if (ffOnly && action != "merge")
        {
            throw new ArgumentException(Strings.Get("FfOnlyNeedsMerge"), nameof(ffOnly));
        }

        if (from is not null && action != "worktree_add")
        {
            throw new ArgumentException(Strings.Get("FromNeedsWorktreeAdd"), nameof(from));
        }

        if (from is not null && !IsValidRefName(from))
        {
            throw new ArgumentException(Strings.Get("FromRefInvalid"), nameof(from));
        }

        if (pushRef is not null && action != "push")
        {
            throw new ArgumentException(Strings.Get("PushRefNeedsPush"), nameof(pushRef));
        }

        if (CommitFirstActions.Contains(action))
        {
            await RequireCleanTreeAsync(repoPath, ct, action == "merge" ? branch : null);
        }

        if (action == "push" && pushRef is null && string.IsNullOrWhiteSpace(branch))
        {
            await RequireAPushableBranchAsync(repoPath, action, ct);
        }
        else if (action == "push" && pushRef is null)
        {
            await RequireBranchHasCommitsAsync(repoPath, branch!, ct);
        }

        if (action == "merge_abort" && !(await git.RunAsync(repoPath, ["rev-parse", "--verify", "-q", "MERGE_HEAD"], ct)).Ok)
        {
            throw new ArgumentException(Strings.Get("MergeAbortNotMerging"), nameof(action));
        }

        var overridden = await CheckRulesAsync(repoPath, action, pushRef is null ? branch : DestinationOf(pushRef), ct);
        if (action == "worktree_add")
        {
            path = ResolveWorktreeAddPath(repoPath, branch, path);
            // Without a from, a new branch starts at the base branch, so it does not depend on what the planning folder is on.
            if (!string.IsNullOrWhiteSpace(branch))
            {
                from ??= (await _base.ReadAsync(repoPath, ct))?.Branch;
            }
        }

        if (action == "worktree_remove")
        {
            await CheckWorktreeRemoveAsync(repoPath, path, ct);
        }

        if (action == "delete_branch" && mergedInto is not null && branch is not null && !await IsAncestorAsync(repoPath, branch, mergedInto, ct))
        {
            throw new ArgumentException(Strings.Format("BranchNotMerged", branch, mergedInto), nameof(branch));
        }

        var planned = HeadSensitive.Contains(action) ? await ReadStateAsync(repoPath, ct) : null;
        var pointerSync = action == "worktree_remove" ? await MovedSubmodulePointersAsync(Path.GetFullPath(Path.Combine(repoPath, path!)), ct) : [];
        var needsHigh = await _base.NeedsHighAsync(repoPath, action, branch, ct);
        if (action == "push" && pushRef is null)
        {
            var baseBranch = (await _base.ReadAsync(repoPath, ct))?.Branch;
            var target = string.IsNullOrWhiteSpace(branch) ? await CurrentBranchAsync(repoPath, ct) : branch;
            if (baseBranch is not null && string.Equals(target, baseBranch, StringComparison.Ordinal))
            {
                // The base branch reaches origin only with a High approval, whether or not it has an upstream yet.
                needsHigh = true;
            }
        }

        var built = BuildPending(repoPath, action, paths, message, branch, overridden, pushRef, path, mergedInto, from) with
        {
            PlannedState = planned,
            PointerSync = pointerSync,
            RequiresHigh = needsHigh,
            WorktreePath = action == "worktree_add" ? Path.GetFullPath(Path.Combine(repoPath, path!)) : null,
            Uncommitted = action == "push" ? await UncommittedAsync(repoPath, ct) : [],
        };
        if (force)
        {
            // A forced removal also takes a worktree with uncommitted changes, including submodule edits. It asks at High.
            built = built with { Arguments = ["worktree", "remove", "--force", path!], Description = "git worktree remove --force " + path, RequiresHigh = true };
        }

        if (action == "worktree_add" && !string.IsNullOrWhiteSpace(branch) && from is null && path is not null
            && (await git.RunAsync(repoPath, ["rev-parse", "--verify", "-q", $"refs/heads/{branch}"], ct)).Ok)
        {
            // The branch already exists: attach it to the new folder instead of creating it (git refuses -b for an existing branch).
            built = built with { Arguments = ["worktree", "add", "--no-track", path, branch], Description = "git worktree add " + path + " " + branch };
        }

        if (ffOnly)
        {
            // ffOnly moves the branch forward without a merge commit; git refuses when the branch has diverged.
            RequireText(branch, Strings.Get("MergeNeedsSource"));
            built = built with { Arguments = ["merge", "--ff-only", branch!], Description = "git merge --ff-only " + branch };
        }

        if (action == "create_branch")
        {
            // The new branch is cut from the checked-out branch; name it, so the approval shows the base.
            var head = await CurrentBranchAsync(repoPath, ct);
            if (head is not null)
            {
                built = built with { Description = built.Description + Strings.Format("CreateBranchFromHead", head) };
            }
        }

        if (action is "commit" or "merge" && await SuperprojectOfAsync(repoPath, ct) is { } superRoot)
        {
            built = await WithPointerFollowersAsync(built, repoPath, superRoot, message, ct);
        }

        // A push or a merge on a branch that is behind origin first merges origin's branch.
        var divergence = action == "merge" || (action == "push" && pushRef is null)
            ? await DivergenceAsync(repoPath, action == "push" ? branch : null, ct)
            : null;
        if (divergence is not null && (action == "merge" || divergence.Ahead > 0)
            && await BehindStepAsync(repoPath, divergence, commitsFirst: false, ct) is { } sync)
        {
            // The merge step needs a clean tree, also when it runs for a push.
            await RequireCleanTreeAsync(repoPath, ct, action == "merge" ? branch : "@{u}");
            built = built with { Preceding = [sync], Description = sync.Description + " && " + built.Description };
        }

        return Register(built);
    }

    // A new worktree is a new folder under the configured root: the repo's worktreeRoot, else the machine setting. With no root set,
    // a path must be given and is used as it is; with a root set, no path means the branch's own folder under it.
    private string? ResolveWorktreeAddPath(string repoPath, string? branch, string? path)
    {
        var repoRules = rules?.For(repoPath);
        var root = WorktreePaths.Root(repoRules?.Rules.Committed.WorktreeRoot, machineWorktreeRoot?.Invoke());
        if (root is null)
        {
            return string.IsNullOrWhiteSpace(path) ? throw new ArgumentException(Strings.Get("WorktreeNoRoot"), nameof(path)) : path;
        }

        if (string.IsNullOrWhiteSpace(branch) && string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException(Strings.Get("WorktreeAddNeedsBranch"), nameof(branch));
        }

        var target = string.IsNullOrWhiteSpace(path) ? WorktreePaths.Folder(root, branch!) : Path.GetFullPath(Path.Combine(repoPath, path));
        if (!WorktreePaths.IsUnder(root, target))
        {
            throw new ArgumentException(Strings.Format("WorktreeOutsideRoot", root), nameof(path));
        }

        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
        {
            throw new ArgumentException(Strings.Format("WorktreeFolderExists", target), nameof(path));
        }

        return target;
    }

    // The superproject that records repoPath as a submodule, or null when repoPath is not a submodule.
    private async Task<string?> SuperprojectOfAsync(string repoPath, CancellationToken ct)
    {
        var result = await git.RunAsync(repoPath, ["rev-parse", "--show-superproject-working-tree"], ct);
        var root = result.Output.Trim();
        return result.Ok && root.Length > 0 && Directory.Exists(root) ? root : null;
    }

    // A commit or merge inside a submodule also records the superproject pointer: stage the submodule path and commit it in the
    // superproject, as followers under the same token. The superproject index must be empty, so only the pointer is committed.
    private async Task<PendingWrite> WithPointerFollowersAsync(PendingWrite main, string subFolder, string superRoot, string? message, CancellationToken ct)
    {
        var staged = await git.RunAsync(superRoot, ["diff", "--cached", "--quiet"], ct);
        if (!staged.Ok)
        {
            throw new ArgumentException(Strings.Get("SubmoduleSuperIndexStaged"), nameof(superRoot));
        }

        var relative = Path.GetRelativePath(Path.GetFullPath(superRoot), Path.GetFullPath(subFolder)).Replace('\\', '/');
        var overridden = await CheckRulesAsync(superRoot, "commit", null, ct);
        var stage = BuildPending(superRoot, "stage", [relative], null, null, overridden: false) with { PlannedState = await ReadStateAsync(superRoot, ct) };
        var commit = BuildPending(superRoot, "commit", null, message ?? $"Update {relative} pointer", null, overridden);
        var followers = new List<PendingWrite> { stage, commit };
        return main with
        {
            Followers = followers,
            Description = string.Join(" && ", new[] { main.Description }.Concat(followers.Select(f => f.Description))),
        };
    }

    // Submodules whose checked-out commit differs from the superproject's recorded pointer. git marks them with "+".
    private async Task<IReadOnlyList<string>> MovedSubmodulePointersAsync(string worktreePath, CancellationToken ct) =>
        MovedPaths(await git.RunAsync(worktreePath, ["submodule", "status"], ct));

    // Creates the branch in every submodule of a new worktree, at the commit its pointer records. A branch already there refuses.
    private async Task<GitResult> CreateSubmoduleBranchesAsync(string worktreePath, string branch, CancellationToken ct)
    {
        var listed = await git.RunAsync(worktreePath, ["submodule", "status", "--recursive"], ct);
        if (!listed.Ok)
        {
            return listed;
        }

        foreach (var line in listed.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // Each line is "<status char><commit> <path> (<describe>)".
            var relative = line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];
            var folder = Path.GetFullPath(Path.Combine(worktreePath, relative));
            var existing = await git.RunAsync(folder, ["show-ref", "--verify", "--quiet", "refs/heads/" + branch], ct);
            if (existing.Ok)
            {
                return new GitResult(false, 1, Strings.Format("SubmoduleBranchExists", relative, branch));
            }

            var created = await git.RunAsync(folder, ["switch", "-c", branch], ct);
            if (!created.Ok)
            {
                return created;
            }
        }

        return new GitResult(true, 0, string.Empty);
    }

    // Every moved submodule, nested ones included. Nested pointers are recorded by their parent submodule, not the worktree.
    private async Task<IReadOnlyList<string>> MovedAnywhereAsync(string worktreePath, CancellationToken ct) =>
        MovedPaths(await git.RunAsync(worktreePath, ["submodule", "status", "--recursive"], ct));

    private static IReadOnlyList<string> MovedPaths(GitResult listed)
    {
        if (!listed.Ok)
        {
            return [];
        }

        return listed.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2 && parts[0].StartsWith('+'))
            .Select(parts => parts[1])
            .ToList();
    }

    // The submodules directly inside a parent: none of them sits between the parent and the child.
    private static IReadOnlyList<SubmoduleInfo> DirectChildren(SubmoduleInfo parent, IReadOnlyList<SubmoduleInfo> all) =>
        all.Where(c => c.Path.StartsWith(parent.Path + "/", StringComparison.Ordinal)
            && !all.Any(m => m.Path.StartsWith(parent.Path + "/", StringComparison.Ordinal) && c.Path.StartsWith(m.Path + "/", StringComparison.Ordinal)))
            .ToList();

    // The path must be a linked worktree of this repo: listed by git, not the main worktree, and not the folder planned from.
    private async Task CheckWorktreeRemoveAsync(string repoPath, string? path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException(Strings.Get("WorktreePathNeeded"), nameof(path));
        }

        var list = await git.RunAsync(repoPath, ["worktree", "list", "--porcelain"], ct);
        var listed = list.Output.Split('\n')
            .Where(line => line.StartsWith("worktree ", StringComparison.Ordinal))
            .Select(line => NormalizePath(line["worktree ".Length..]))
            .ToList();
        var target = NormalizePath(Path.Combine(repoPath, path));
        if (!listed.Contains(target, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException(Strings.Get("WorktreeNotListed"), nameof(path));
        }

        if (listed.Count > 0 && string.Equals(listed[0], target, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(Strings.Get("WorktreeIsMain"), nameof(path));
        }

        if (string.Equals(NormalizePath(repoPath), target, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(Strings.Get("WorktreeIsCurrent"), nameof(path));
        }
    }

    private static string NormalizePath(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');

    // True when ancestor is reachable from descendant. Used before any force delete, at plan time and again at confirm.
    private async Task<bool> IsAncestorAsync(string repoPath, string ancestor, string descendant, CancellationToken ct) =>
        (await git.RunAsync(repoPath, ["merge-base", "--is-ancestor", ancestor, descendant], ct)).Ok;

    /// <summary>
    /// Plans several writes under one token. Each action is checked against the rules at plan time. paths, message and branch
    /// go to every step that needs them. Nothing runs until <see cref="ConfirmAsync"/>, which runs the steps in order and stops at the first failure.
    /// </summary>
    public async Task<PendingSequence> PlanSequenceAsync(
        string repoPath,
        IReadOnlyList<string> actions,
        IReadOnlyList<string>? paths = null,
        string? message = null,
        string? branch = null,
        CancellationToken ct = default,
        string? pushRef = null,
        string? mergeRef = null)
    {
        // A sequence that commits first may run on a dirty tree; one without a commit may not merge or pull into a dirty tree.
        if (!actions.Contains("commit") && actions.Any(CommitFirstActions.Contains))
        {
            await RequireCleanTreeAsync(repoPath, ct);
        }

        if (actions.Contains("merge_abort"))
        {
            // Abort is a recovery step for a merge that stopped; it cannot wait behind earlier steps in a sequence.
            throw new ArgumentException(Strings.Get("MergeAbortNotInSequence"), nameof(actions));
        }

        if (actions.Count == 0)
        {
            throw new ArgumentException(Strings.Get("SequenceNeedsSteps"), nameof(actions));
        }

        var steps = new List<PendingWrite>();
        foreach (var action in actions)
        {
            // pushRef goes only to push steps; other steps keep the plain branch.
            // A merge step merges mergeRef; branch is the target of the other steps and is not its ref.
            var stepBranch = action == "merge" ? mergeRef ?? throw new ArgumentException(Strings.Get("SequenceMergeNeedsMergeRef"), nameof(mergeRef)) : branch;
            var stepPushRef = action == "push" ? pushRef : null;
            var overridden = await CheckRulesAsync(repoPath, action, stepPushRef is null ? stepBranch : DestinationOf(stepPushRef), ct);
            steps.Add(BuildPending(repoPath, action, paths, message, stepBranch, overridden, stepPushRef) with { RequiresHigh = await _base.NeedsHighAsync(repoPath, action, stepBranch, ct) });
        }

        var first = steps.FindIndex(s => s.Action is "push" or "merge");
        if (first >= 0 && pushRef is null)
        {
            var push = steps[first].Action == "push";
            var commitsFirst = steps.Take(first).Any(s => s.Action == "commit");
            var divergence = await DivergenceAsync(repoPath, push ? branch : null, ct);
            if ((!push || commitsFirst || divergence?.Ahead > 0)
                && await BehindStepAsync(repoPath, divergence, commitsFirst, ct) is { } sync)
            {
                if (!commitsFirst)
                {
                    await RequireCleanTreeAsync(repoPath, ct, push ? "@{u}" : null);
                }

                steps.Insert(first, sync);
            }
        }

        // One state read covers the whole sequence: it is checked before the first step only (see RunSequenceAsync).
        var planned = actions.Any(HeadSensitive.Contains) ? await ReadStateAsync(repoPath, ct) : null;
        var sequence = new PendingSequence(
            Token: Guid.NewGuid().ToString("N"),
            Steps: steps,
            Description: string.Join(" && ", steps.Select(s => s.Description)),
            PlannedState: planned)
        {
            Uncommitted = actions.Contains("push") && !actions.Contains("commit") ? await UncommittedAsync(repoPath, ct) : [],
        };
        _sequences[sequence.Token] = sequence;
        return sequence;
    }

    /// <summary>
    /// Plans a batch delete of local branches under one token. Each branch must already be merged into mergedInto, checked here and
    /// again at confirm. One delete step per branch; the whole batch is one token, so one approval (High when any step needs it).
    /// </summary>
    public async Task<PendingSequence> PlanLocalDeletesAsync(string repoPath, IReadOnlyList<string> branches, string? mergedInto, CancellationToken ct = default)
    {
        if (branches.Count == 0)
        {
            throw new ArgumentException(Strings.Get("LocalDeleteNeedsBranches"), nameof(branches));
        }

        if (string.IsNullOrWhiteSpace(mergedInto))
        {
            throw new ArgumentException(Strings.Get("RemoteDeleteNeedsMergedInto"), nameof(mergedInto));
        }

        var steps = new List<PendingWrite>();
        foreach (var branch in branches)
        {
            if (!IsValidRefName(branch))
            {
                throw new ArgumentException(Strings.Get("PushRefInvalid"), nameof(branches));
            }

            if (!await IsAncestorAsync(repoPath, branch, mergedInto, ct))
            {
                throw new ArgumentException(Strings.Format("BranchNotMerged", branch, mergedInto), nameof(branches));
            }

            var overridden = await CheckRulesAsync(repoPath, "delete_branch", branch, ct);
            steps.Add(BuildPending(repoPath, "delete_branch", null, null, branch, overridden, null, null, mergedInto)
                with { RequiresHigh = await _base.NeedsHighAsync(repoPath, "delete_branch", branch, ct) });
        }

        return Store(steps);
    }

    /// <summary>
    /// Plans a batch delete of remote branches under one token. Each branch must already be merged into mergedInto, checked here and
    /// again at confirm before any delete runs. One push-delete step per branch; the whole batch is one destructive token, so one High approval.
    /// </summary>
    public async Task<PendingSequence> PlanRemoteDeletesAsync(string repoPath, IReadOnlyList<string> branches, string? mergedInto, CancellationToken ct = default)
    {
        if (branches.Count == 0)
        {
            throw new ArgumentException(Strings.Get("RemoteDeleteNeedsBranches"), nameof(branches));
        }

        if (string.IsNullOrWhiteSpace(mergedInto))
        {
            throw new ArgumentException(Strings.Get("RemoteDeleteNeedsMergedInto"), nameof(mergedInto));
        }

        var steps = new List<PendingWrite>();
        foreach (var branch in branches)
        {
            if (!IsValidRefName(branch))
            {
                throw new ArgumentException(Strings.Get("PushRefInvalid"), nameof(branches));
            }

            if (!await IsAncestorAsync(repoPath, RemoteRef(branch), mergedInto, ct))
            {
                throw new ArgumentException(Strings.Format("BranchNotMerged", branch, mergedInto), nameof(branches));
            }

            var overridden = await CheckRulesAsync(repoPath, "push", branch, ct);
            steps.Add(BuildPending(repoPath, "push", null, null, null, overridden, ":" + branch, null, mergedInto));
        }

        var sequence = new PendingSequence(
            Token: Guid.NewGuid().ToString("N"),
            Steps: steps,
            Description: string.Join(" && ", steps.Select(s => s.Description)));
        _sequences[sequence.Token] = sequence;
        return sequence;
    }

    /// <summary>Each submodule of the repo with its commit, branch, uncommitted changes and unpushed commits. Uninitialized ones are listed without checks.</summary>
    public async Task<IReadOnlyList<SubmoduleInfo>> SubmoduleStatusAsync(string repoPath, CancellationToken ct = default)
    {
        var listed = await git.RunAsync(repoPath, ["submodule", "status", "--recursive"], ct);
        if (!listed.Ok)
        {
            return [];
        }

        var result = new List<SubmoduleInfo>();
        foreach (var line in listed.Output.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 1))
        {
            // Status character, then the commit, a space, the path, and an optional " (describe)" at the end.
            var state = line[0];
            var body = line[1..];
            var space = body.IndexOf(' ');
            if (space <= 0)
            {
                continue;
            }

            var commit = body[..space];
            var rest = body[(space + 1)..];
            var describe = rest.LastIndexOf(" (", StringComparison.Ordinal);
            var path = describe > 0 && rest.EndsWith(')') ? rest[..describe] : rest;
            if (state == '-')
            {
                result.Add(new SubmoduleInfo(path, commit, null, false, 0));
                continue;
            }

            var folder = Path.Combine(repoPath, path);
            var branch = (await git.RunAsync(folder, ["rev-parse", "--abbrev-ref", "HEAD"], ct)).Output.Trim();
            var dirty = (await git.RunAsync(folder, ["status", "--porcelain"], ct)).Output.Trim().Length > 0;
            var unpushed = (await git.RunAsync(folder, ["log", "--branches", "--not", "--remotes", "--oneline"], ct)).Output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
            result.Add(new SubmoduleInfo(path, commit, branch, dirty, unpushed));
        }

        return result;
    }

    /// <summary>
    /// Plans a submodule push and the superproject pointer commit under one token: push the branch in the submodule folder, then stage and
    /// commit the pointer. Rules are read from the superproject. The submodule HEAD is recorded at plan and checked before the push runs.
    /// </summary>
    public async Task<PendingSequence> PlanSubmodulePushAsync(string repoPath, string submodulePath, string branch, string message, CancellationToken ct = default)
    {
        var folder = Path.Combine(repoPath, submodulePath);
        var overridden = await CheckRulesAsync(repoPath, "push", branch, ct);
        var subState = await ReadStateAsync(folder, ct);
        var commit = subState.Head ?? throw new ArgumentException(Strings.Get("SubmoduleNoHead"), nameof(submodulePath));
        var push = BuildPending(folder, "push", null, null, branch, overridden) with { RulesPath = repoPath, PlannedState = subState };
        var stage = BuildPending(repoPath, "stage", [submodulePath], null, null, overridden: false) with { OnOrigin = new PointerOnOrigin(folder, commit, branch) };
        var pointerCommit = BuildPending(repoPath, "commit", null, message, null, overridden: false);
        var sequence = new PendingSequence(
            Token: Guid.NewGuid().ToString("N"),
            Steps: [push, stage, pointerCommit],
            Description: string.Join(" && ", push.Description, stage.Description, pointerCommit.Description));
        _sequences[sequence.Token] = sequence;
        return sequence;
    }

    /// <summary>
    /// Plans the removal of a worktree under one token. Each initialized submodule with uncommitted changes is staged and committed with
    /// message, and each one with unpushed commits is pushed on its own branch, deepest first. The remove step then commits the moved
    /// pointers, deinitializes the submodules and removes the worktree. A worktree with clean submodules plans only the remove.
    /// A nested submodule whose parent changes only because of it needs a second pass: the remove refuses until the parent is clean.
    /// </summary>
    public async Task<PendingSequence> PlanWorktreeRemoveAsync(string repoPath, string path, string? message, CancellationToken ct = default)
    {
        var overriddenRemove = await CheckRulesAsync(repoPath, "worktree_remove", null, ct);
        await CheckWorktreeRemoveAsync(repoPath, path, ct);
        var worktree = Path.GetFullPath(Path.Combine(repoPath, path));
        var submodules = await SubmoduleStatusAsync(worktree, ct);
        var moved = (await MovedAnywhereAsync(worktree, ct)).ToHashSet(StringComparer.Ordinal);

        // Deepest first, so a submodule's children are decided before it. A submodule commits when it has changes, or when a direct
        // child commits or has a moved pointer: the commit records the child's new commit in the submodule's own tree.
        var ordered = submodules.Where(s => s.Branch is not null).OrderByDescending(s => s.Path.Count(c => c == '/')).ToList();
        var willCommit = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var sub in ordered)
        {
            var childMoves = DirectChildren(sub, submodules).Any(c => willCommit.GetValueOrDefault(c.Path) || moved.Contains(c.Path));
            willCommit[sub.Path] = sub.Dirty || childMoves;
        }

        var steps = new List<PendingWrite>();
        var committed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sub in ordered.Where(s => willCommit[s.Path] || s.Unpushed > 0))
        {
            if (sub.Branch == "HEAD")
            {
                throw new ArgumentException(Strings.Format("WorktreeSubmoduleDetached", sub.Path), nameof(path));
            }

            var folder = Path.Combine(worktree, sub.Path);
            var state = await ReadStateAsync(folder, ct);
            if (willCommit[sub.Path])
            {
                if (string.IsNullOrWhiteSpace(message))
                {
                    throw new ArgumentException(Strings.Format("WorktreeRemoveNeedsMessage", sub.Path), nameof(message));
                }

                var commitOverridden = await CheckRulesAsync(folder, "commit", null, ct);
                steps.Add(BuildPending(folder, "stage", ["."], null, null, overridden: false) with { PlannedState = state });
                steps.Add(BuildPending(folder, "commit", null, message, null, commitOverridden));
                committed.Add(sub.Path);
            }

            var pushOverridden = await CheckRulesAsync(repoPath, "push", sub.Branch, ct);
            var push = BuildPending(folder, "push", null, null, sub.Branch, pushOverridden) with { RulesPath = repoPath };
            steps.Add(willCommit[sub.Path] ? push : push with { PlannedState = state });
        }

        // The worktree's own index holds only top-level submodule pointers. Nested ones are recorded by their parents above.
        var topLevel = submodules.Where(s => !submodules.Any(m => s.Path.StartsWith(m.Path + "/", StringComparison.Ordinal))).ToList();
        var pointers = topLevel.Where(s => moved.Contains(s.Path) || committed.Contains(s.Path)).Select(s => s.Path).ToList();
        steps.Add(BuildPending(repoPath, "worktree_remove", null, null, null, overriddenRemove, null, path, null) with { PointerSync = pointers });

        var sequence = new PendingSequence(
            Token: Guid.NewGuid().ToString("N"),
            Steps: steps,
            Description: string.Join(" && ", steps.Select(s => s.Description)));
        _sequences[sequence.Token] = sequence;
        return sequence;
    }

    // Version tags only: vX.Y.Z. Anything else is a name a release does not use.
    private static readonly System.Text.RegularExpressions.Regex VersionTagName = new(@"^v\d+\.\d+\.\d+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The commit each tag on origin points to (peeled for annotated tags), or null when origin cannot be read.</summary>
    private async Task<IReadOnlyDictionary<string, string>?> RemoteTagCommitsAsync(string repoPath, CancellationToken ct)
    {
        var result = await git.RunAsync(repoPath, ["ls-remote", "--tags", "origin"], ct);
        if (!result.Ok)
        {
            return null;
        }

        var commits = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('\t');
            if (parts.Length != 2 || !parts[1].StartsWith("refs/tags/", StringComparison.Ordinal))
            {
                continue;
            }

            // A peeled line (^{}) is the commit an annotated tag points to, so it wins over the tag object's own line.
            var peeled = parts[1].EndsWith("^{}", StringComparison.Ordinal);
            var name = parts[1]["refs/tags/".Length..].Replace("^{}", string.Empty, StringComparison.Ordinal);
            if (peeled || !commits.ContainsKey(name))
            {
                commits[name] = parts[0];
            }
        }

        return commits;
    }

    /// <summary>Plans an annotated version tag at rev. Refused when the tag exists locally or on origin, or origin cannot be read.</summary>
    public async Task<PendingWrite> PlanTagAsync(string repoPath, string name, string rev, string message, CancellationToken ct = default)
    {
        if (!VersionTagName.IsMatch(name))
        {
            throw new ArgumentException(Strings.Format("TagNameRefused", name), nameof(name));
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException(Strings.Get("TagNeedsMessage"), nameof(message));
        }

        if ((await git.RunAsync(repoPath, ["rev-parse", "-q", "--verify", "refs/tags/" + name + "^{commit}"], ct)).Ok)
        {
            throw new ArgumentException(Strings.Format("TagExistsLocally", name), nameof(name));
        }

        var remote = await RemoteTagCommitsAsync(repoPath, ct) ?? throw new ArgumentException(Strings.Format("TagRemoteUnknown", name), nameof(name));
        if (remote.ContainsKey(name))
        {
            throw new ArgumentException(Strings.Format("TagExistsOnOrigin", name), nameof(name));
        }

        var resolved = await git.RunAsync(repoPath, ["rev-parse", "--verify", rev + "^{commit}"], ct);
        if (!resolved.Ok)
        {
            throw new ArgumentException(Strings.Format("TagRevUnknown", rev), nameof(rev));
        }

        var sha = resolved.Output.Trim();
        string[] tagArgs = ["tag", "-a", name, "-m", message, sha];
        return Register(new PendingWrite(
            Token: Guid.NewGuid().ToString("N"),
            Action: "tag",
            Description: "git " + string.Join(" ", tagArgs.Select(Quote)),
            Arguments: tagArgs,
            RepoPath: repoPath));
    }

    /// <summary>Plans a push of a local version tag to origin. Refused when the tag is not local, is already on origin, or has moved.</summary>
    public async Task<PendingWrite> PlanPushTagAsync(string repoPath, string name, CancellationToken ct = default)
    {
        if (!VersionTagName.IsMatch(name))
        {
            throw new ArgumentException(Strings.Format("TagNameRefused", name), nameof(name));
        }

        var local = await git.RunAsync(repoPath, ["rev-parse", "-q", "--verify", "refs/tags/" + name + "^{commit}"], ct);
        if (!local.Ok)
        {
            throw new ArgumentException(Strings.Format("TagNotLocal", name), nameof(name));
        }

        var remote = await RemoteTagCommitsAsync(repoPath, ct) ?? throw new ArgumentException(Strings.Format("TagRemoteUnknown", name), nameof(name));
        if (remote.TryGetValue(name, out var onOrigin))
        {
            if (onOrigin == local.Output.Trim())
            {
                throw new ArgumentException(Strings.Format("TagAlreadyOnOrigin", name), nameof(name));
            }

            throw new ArgumentException(Strings.Format("TagMoved", name), nameof(name));
        }

        string[] pushArgs = ["push", "origin", "refs/tags/" + name + ":refs/tags/" + name];
        return Register(new PendingWrite(
            Token: Guid.NewGuid().ToString("N"),
            Action: "push_tag",
            Description: "git " + string.Join(" ", pushArgs.Select(Quote)),
            Arguments: pushArgs,
            RepoPath: repoPath));
    }

    /// <summary>
    /// Whether a release tag is ready to publish. TagOnOrigin: the tag is on origin. CommitOnOrigin: its commit is on some origin branch.
    /// Null means origin could not say. Ready is false when the tag is missing, null when either fact is unknown.
    /// </summary>
    public sealed record ReleaseReadiness(string Tag, bool? TagOnOrigin, bool? CommitOnOrigin)
    {
        public bool? Ready => TagOnOrigin == false ? false : TagOnOrigin is null || CommitOnOrigin is null ? null : CommitOnOrigin.Value;
    }

    /// <summary>Reads whether the tag is on origin and its commit is on an origin branch. Reads only; it changes nothing.</summary>
    public async Task<ReleaseReadiness> ReleaseReadyAsync(string repoPath, string tag, CancellationToken ct = default)
    {
        var remote = await RemoteTagCommitsAsync(repoPath, ct);
        if (remote is null)
        {
            return new ReleaseReadiness(tag, null, null);
        }

        if (!remote.TryGetValue(tag, out var commit))
        {
            return new ReleaseReadiness(tag, false, null);
        }

        var fetch = await git.RunAsync(repoPath, ["fetch", "origin"], ct);
        var contains = fetch.Ok ? await git.RunAsync(repoPath, ["branch", "-r", "--contains", commit], ct) : null;
        if (contains is null || !contains.Ok)
        {
            return new ReleaseReadiness(tag, true, null);
        }

        var onBranch = contains.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(line => line.StartsWith("origin/", StringComparison.Ordinal));
        return new ReleaseReadiness(tag, true, onBranch);
    }

    // The submodule commit must be on origin/<branch> before the pointer commit. A fetch or git error is "could not verify", never "not pushed".
    private async Task<string?> PointerNotOnOriginAsync(PointerOnOrigin pointer, CancellationToken ct)
    {
        var fetch = await git.RunAsync(pointer.Folder, ["fetch", "origin"], ct);
        if (!fetch.Ok)
        {
            return Strings.Get("SubmoduleCouldNotVerify");
        }

        var ancestor = await git.RunAsync(pointer.Folder, ["merge-base", "--is-ancestor", pointer.Commit, RemoteRef(pointer.Branch)], ct);
        if (ancestor.Ok)
        {
            return null;
        }

        return ancestor.ExitCode == 1
            ? Strings.Format("SubmoduleNotOnOrigin", pointer.Commit, pointer.Branch)
            : Strings.Get("SubmoduleCouldNotVerify");
    }

    // A push with no branch pushes the checked-out branch: refuse a detached HEAD, and a branch with no commits ahead of its upstream.
    // When git cannot count (no upstream), the push is planned and git decides.
    private async Task RequireAPushableBranchAsync(string repoPath, string action, CancellationToken ct)
    {
        var head = await CurrentBranchAsync(repoPath, ct);
        if (head is null || head == "HEAD")
        {
            throw new ArgumentException(Strings.Get("PushDetachedHead"), nameof(action));
        }

        var ahead = await git.RunAsync(repoPath, ["rev-list", "--count", "@{u}..HEAD"], ct);
        if (ahead.Ok && int.TryParse(ahead.Output.Trim(), out var count) && count == 0)
        {
            throw new ArgumentException(Strings.Get("PushNothingNew"), nameof(action));
        }
    }

    // A push of a named branch with nothing ahead of its upstream is refused, as a push with no branch is. With no upstream, git decides.
    private async Task RequireBranchHasCommitsAsync(string repoPath, string branch, CancellationToken ct)
    {
        var ahead = await git.RunAsync(repoPath, ["rev-list", "--count", $"{branch}@{{u}}..{branch}"], ct);
        if (ahead.Ok)
        {
            if (int.TryParse(ahead.Output.Trim(), out var count) && count == 0)
            {
                throw new ArgumentException(Strings.Get("PushNothingNew"), nameof(branch));
            }

            return;
        }

        // No upstream yet (a plain "git push origin <branch>" sets none): compare with origin/<branch> when it exists.
        var remote = "refs/remotes/origin/" + branch;
        if ((await git.RunAsync(repoPath, ["rev-parse", "--verify", "-q", remote], ct)).Ok)
        {
            var notOnRemote = await git.RunAsync(repoPath, ["rev-list", "--count", branch, "--not", remote], ct);
            if (notOnRemote.Ok && int.TryParse(notOnRemote.Output.Trim(), out var missing) && missing == 0)
            {
                throw new ArgumentException(Strings.Get("PushNothingNew"), nameof(branch));
            }

            return;
        }

        // Never pushed: nothing is new when the branch has no commits on top of the base branch.
        // Without a configured default branch, try wip, then main, so a repo without wip is still checked.
        var configured = rules?.For(repoPath)?.Rules.Committed.DefaultBranch;
        var baseBranches = configured is null ? new[] { "wip", "main" } : new[] { configured };
        foreach (var baseBranch in baseBranches)
        {
            var onBase = await git.RunAsync(repoPath, ["rev-list", "--count", branch, "--not", baseBranch], ct);
            if (!onBase.Ok)
            {
                continue;
            }

            if (int.TryParse(onBase.Output.Trim(), out var fresh) && fresh == 0)
            {
                throw new ArgumentException(Strings.Get("PushNothingNew"), nameof(branch));
            }

            return;
        }
    }

    // The remote-tracking ref that a remote branch delete removes; the merge check reads this ref.
    private static string RemoteRef(string branch) => "refs/remotes/origin/" + branch;

    /// <summary>Plans a write without checking the rules. Returns the exact command and a token; runs nothing. The tools use <see cref="PlanAsync"/>.</summary>
    public PendingWrite Plan(string repoPath, string action, IReadOnlyList<string>? paths = null, string? message = null, string? branch = null) =>
        Register(BuildPending(repoPath, action, paths, message, branch, overridden: false));

    // Returns true when a rule refused the write and a waiver was used for it. Throws when a rule refuses and no waiver is left.
    private async Task<bool> CheckRulesAsync(string repoPath, string action, string? branch, CancellationToken ct)
    {
        if (rules?.For(repoPath) is { } source && !source.Rules.IsEmpty && WriteActions.Contains(action))
        {
            var current = RuleGuard.NeedsCurrentBranch(action, branch) ? await CurrentBranchAsync(repoPath, ct) : null;
            if (RuleGuard.Check(source.Rules, action, branch, current) is { } refusal)
            {
                if (!RuleOverrides.TryConsume(source.Root, refusal.Action, refusal.Branch, DateTime.UtcNow))
                {
                    var id = RuleOverrides.Request(source.Root, refusal.Action, refusal.Branch, DateTime.UtcNow);
                    throw new RuleRefusedException(refusal.Message + " " + Strings.Format("RuleOverrideHint", source.Root, id));
                }

                return true;
            }
        }

        return false;
    }

    private PendingWrite Register(PendingWrite pending)
    {
        _pending[pending.Token] = pending;
        return pending;
    }

    // The files a push leaves behind, new files included. Each line is two status letters, a space and the path.
    private async Task<IReadOnlyList<string>> UncommittedAsync(string repoPath, CancellationToken ct)
    {
        var status = await git.RunAsync(repoPath, ["status", "--porcelain", "--ignore-submodules=untracked"], ct);
        return status.Ok
            ? status.Output.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 3).Select(l => l[3..]).ToList()
            : [];
    }

    // The destination branch of a push-to-ref: "dst" pushes HEAD to dst, "src:dst" pushes src to dst. Rules check the destination.
    internal static string DestinationOf(string pushRef) => pushRef.Split(':')[^1];

    // "dst" -> "HEAD:refs/heads/dst"; "src:dst" -> "src:refs/heads/dst". Anything else is refused.
    // Actions that change the working tree. A push only sends commits, so it is not one of them.
    private static readonly HashSet<string> CommitFirstActions = ["merge", "pull"];

    /// <summary>
    /// Refuses a tree with tracked edits. With againstRef, only the paths the change from HEAD to againstRef would touch count:
    /// unrelated edits (a submodule pointer, another file) do not block a merge or a pull-in that leaves them alone.
    /// </summary>
    private async Task RequireCleanTreeAsync(string repoPath, CancellationToken ct, string? againstRef = null)
    {
        var scope = new List<string>();
        if (againstRef is not null)
        {
            var touched = await git.RunAsync(repoPath, ["diff", "--name-only", "HEAD..." + againstRef], ct);
            if (touched.Ok)
            {
                scope = touched.Output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                if (scope.Count == 0)
                {
                    return;
                }
            }
        }

        var args = new List<string> { "status", "--porcelain", "--untracked-files=no" };
        if (scope.Count > 0)
        {
            args.Add("--");
            args.AddRange(scope);
        }

        var status = await git.RunAsync(repoPath, args, ct);
        if (status.Ok && !string.IsNullOrWhiteSpace(status.Output))
        {
            throw new ArgumentException(Strings.Format("CommitFirst", status.Output.Trim()));
        }
    }

    private static string PushRefspec(string pushRef)
    {
        // A leading colon deletes the destination branch on origin (":branch"), the same as git push origin :branch.
        if (pushRef.StartsWith(':'))
        {
            var deleted = pushRef[1..];
            if (!IsValidRefName(deleted))
            {
                throw new ArgumentException(Strings.Get("PushRefInvalid"), nameof(pushRef));
            }

            return ":refs/heads/" + deleted;
        }

        var parts = pushRef.Split(':');
        if (parts.Length > 2)
        {
            throw new ArgumentException(Strings.Get("PushRefInvalid"), nameof(pushRef));
        }

        // "refs/heads/x" is the same branch as "x": accept either form so the destination is never doubled.
        var source = parts.Length == 2 ? StripHeads(parts[0]) : "HEAD";
        var destination = StripHeads(parts[^1]);
        if (!IsValidRefName(source) || !IsValidRefName(destination))
        {
            throw new ArgumentException(Strings.Get("PushRefInvalid"), nameof(pushRef));
        }

        return source + ":refs/heads/" + destination;
    }

    private static string StripHeads(string name) =>
        name.StartsWith("refs/heads/", StringComparison.Ordinal) ? name["refs/heads/".Length..] : name;

    // A conservative branch-name check: no leading dash, no "..", no spaces, only letters, digits, '/', '.', '_' and '-'.
    private static bool IsValidRefName(string name) => RefName.IsValid(name);

    private static PendingWrite BuildPending(string repoPath, string action, IReadOnlyList<string>? paths, string? message, string? branch, bool overridden, string? pushRef = null, string? path = null, string? mergedInto = null, string? from = null)
    {
        if (!WriteActions.Contains(action))
        {
            throw new ArgumentException(Strings.Format("UnknownWriteAction", action, string.Join(", ", WriteActions)), nameof(action));
        }

        var args = BuildArguments(action, paths, message, branch, pushRef, path, mergedInto, from);
        return new PendingWrite(
            Token: Guid.NewGuid().ToString("N"),
            Action: action,
            Description: "git " + string.Join(" ", args.Select(Quote)),
            Arguments: args,
            RepoPath: repoPath,
            Branch: pushRef is null ? branch : DestinationOf(pushRef),
            Overridden: overridden,
            MergedInto: mergedInto);
    }

    /// <summary>
    /// Runs a planned write, or a planned sequence, once. An unknown or reused token is refused. The rules are checked again here,
    /// so a rule added between plan and confirm is seen; a write that was waived at plan time is not checked again.
    /// </summary>
    /// <summary>The worktrees a planned token adds or removes, as (action, full path), read before confirm. Empty for other tokens.</summary>
    public IReadOnlyList<(string Action, string Path)> WorktreeStepsOf(string token)
    {
        if (_sequences.TryGetValue(token, out var sequence))
        {
            return sequence.Steps.Select(StepWorktree).OfType<(string Action, string Path)>().ToList();
        }

        return _pending.TryGetValue(token, out var pending) && StepWorktree(pending) is { } one ? [one] : [];
    }

    private static (string Action, string Path)? StepWorktree(PendingWrite step) => step.Action switch
    {
        "worktree_add" => (step.Action, step.WorktreePath!),
        "worktree_remove" => (step.Action, step.Arguments[^1]),
        _ => null,
    };

    public async Task<GitResult> ConfirmAsync(string token, CancellationToken ct = default, string? chatId = null)
    {
        if (_sequences.TryRemove(token, out var sequence))
        {
            return await RunSequenceAsync(sequence, ct, chatId);
        }

        if (_switches.TryRemove(token, out var safeSwitch))
        {
            return await RunSafeSwitchAsync(safeSwitch, ct);
        }

        if (!_pending.TryRemove(token, out var pending))
        {
            return new GitResult(false, -1, Strings.Get("UnknownToken"));
        }
        // A submodule commit or merge with a pointer follower runs its steps as one sequence, so every per-step check applies.
        if (pending.Followers.Count > 0 || pending.Preceding.Count > 0)
        {
            var steps = new List<PendingWrite>(pending.Preceding) { pending with { Followers = [], Preceding = [] } };
            steps.AddRange(pending.Followers);
            return await RunSequenceAsync(new PendingSequence(token, steps, pending.Description), ct);
        }

        if (await RefusalAsync(pending, ct) is { } refusal)
        {
            return new GitResult(false, -1, Strings.Format("RulesChangedBeforeConfirm", refusal));
        }

        if (pending.PlannedState is { } planned && await ReadStateAsync(pending.RepoPath, ct) != planned)
        {
            return new GitResult(false, -1, Strings.Get("HeadMovedBeforeConfirm"));
        }

        if (await BaseChangedAsync(pending, ct))
        {
            return new GitResult(false, -1, Strings.Get("BaseChangedBeforeConfirm"));
        }

        // A force delete is only safe while the branch is still merged; the branch may have moved since planning.
        if (pending.MergedInto is { } into && pending.Branch is { } deleted && !await IsAncestorAsync(pending.RepoPath, deleted, into, ct))
        {
            return new GitResult(false, -1, Strings.Format("BranchNotMergedBeforeConfirm", deleted, into));
        }

        return await RunWriteAsync(pending, ct);
    }

    // Actions whose result depends on which commit or branch is checked out. Only these take a plan-time state.
    /// <summary>True when this service holds the token, planned or as a sequence. The shared confirm uses it to route a token to git or gh.</summary>
    public bool Knows(string token) => _pending.ContainsKey(token) || _sequences.ContainsKey(token) || _switches.ContainsKey(token);

    /// <summary>The exact command a planned token will run (a sequence reads as its steps joined), or null for an unknown token. The approval prompt shows it.</summary>
    public string? Describe(string token) =>
        _switches.TryGetValue(token, out var safeSwitch) ? safeSwitch.Description
        : _sequences.TryGetValue(token, out var sequence) ? sequence.Description
        : _pending.TryGetValue(token, out var pending) ? pending.Description
        : null;

    /// <summary>True when a planned write, or any step of a planned sequence, is a delete or a forced push. Confirm asks the person at High for these.</summary>
    public bool IsDestructive(string token)
    {
        if (_switches.TryGetValue(token, out var safeSwitch))
        {
            return safeSwitch.RequiresHigh;
        }

        if (_sequences.TryGetValue(token, out var sequence))
        {
            return sequence.Steps.Any(IsDestructiveStep);
        }

        return _pending.TryGetValue(token, out var pending) && (IsDestructiveStep(pending) || pending.Followers.Any(IsDestructiveStep));
    }

    /// <summary>A delete of a branch or worktree, or a push that is forced (--force, --force-with-lease, -f or a + refspec).</summary>
    public static bool IsDestructiveStep(PendingWrite write) =>
        write.RequiresHigh
        || write.Action is "delete_branch" or "reset" or "push_tag"
        || (write.Action == "push" && write.Arguments.Any(a => a.StartsWith("--force", StringComparison.Ordinal) || a == "-f" || a.StartsWith('+') || a.StartsWith(':')));

    private static readonly HashSet<string> HeadSensitive = ["commit", "push", "pull", "delete_branch", "merge", "reset"];

    // HEAD and branch now. A failed rev-parse (an unborn HEAD, or no repo) reads as null, which still compares as a value.
    private async Task<RepoState> ReadStateAsync(string repoPath, CancellationToken ct)
    {
        var head = await git.RunAsync(repoPath, ["rev-parse", "HEAD"], ct);
        var branch = await git.RunAsync(repoPath, ["rev-parse", "--abbrev-ref", "HEAD"], ct);
        return new RepoState(head.Ok ? head.Output.Trim() : null, branch.Ok ? branch.Output.Trim() : null);
    }

    // Runs one approved write. The VS Code route takes it when a window has the folder open and VS Code does exactly what the
    // approved command does; otherwise git.exe runs it. The token is already spent, so a route failure is final.
    private async Task<GitResult> RunWriteAsync(PendingWrite pending, CancellationToken ct)
    {
        if (vsCode is not null && !pending.AbortOnFailure && VsCodeRoute(pending) is { } route
            && await vsCode.TryRunAsync(pending.RepoPath, route.Action, route.Arguments, ct) is { } routed)
        {
            return routed.Ok || routed.Output.Length > 0
                ? routed
                : new GitResult(false, -1, Strings.Format("VsCodeRouteFailed", route.Action));
        }

        var args = pending.Arguments;
        if (pending.Action == "worktree_remove")
        {
            var worktreePath = Path.GetFullPath(Path.Combine(pending.RepoPath, pending.Arguments[^1]));
            // A Visual Studio instance with a solution in the worktree holds its files open. Close the solution first, saving
            // its documents as safe_switch does. If it will not close, nothing is removed.
            if (ide is not null && await ide.CloseAsync(worktreePath, ct) is { Error: { } closeError })
            {
                return new GitResult(false, -1, Strings.Format("WorktreeIdeNotClosed", closeError));
            }

            // The pointers that were approved at plan time must still be the ones to record.
            if (!(await MovedSubmodulePointersAsync(worktreePath, ct)).SequenceEqual(pending.PointerSync, StringComparer.Ordinal))
            {
                return new GitResult(false, -1, Strings.Get("WorktreeSubmodulesMoved"));
            }

            var (refusal, hasSubmodules, anyInitialized) = await CheckSubmodulesCleanAsync(worktreePath, ct);
            if (refusal is not null)
            {
                return refusal;
            }

            // The clean check above has confirmed each moved submodule is pushed, so its new commit can be recorded.
            // The pointer commits run before the deinit: a failed commit then leaves the worktree whole.
            foreach (var sub in pending.PointerSync)
            {
                var add = await git.RunAsync(worktreePath, ["add", "--", sub], ct);
                var commit = add.Ok ? await git.RunAsync(worktreePath, ["commit", "-m", $"Update {sub} pointer"], ct) : add;
                if (!commit.Ok)
                {
                    return new GitResult(false, commit.ExitCode, commit.Output);
                }
            }

            if (anyInitialized)
            {
                var deinit = await git.RunAsync(worktreePath, ["submodule", "deinit", "-f", "--all"], ct);
                if (!deinit.Ok)
                {
                    return new GitResult(false, deinit.ExitCode, deinit.Output);
                }
            }

            // git refuses to remove a worktree whose index has submodule entries, even after deinit. The checks above
            // already confirmed they are clean and pushed, so --force only skips that refusal.
            if (hasSubmodules)
            {
                args = ["worktree", "remove", "--force", pending.Arguments[^1]];
            }
        }

        var result = await git.RunAsync(pending.RepoPath, args, ct);
        if (pending.Action == "merge" && result.Ok)
        {
            // A merge can leave submodules uninitialized (status "-"). Initialize only those, at the commit the merge recorded;
            // initialized submodules keep their merge commits, which the sync commit records afterwards.
            var status = await git.RunAsync(pending.RepoPath, ["submodule", "status"], ct);
            foreach (var line in status.Output.Split('\n').Where(l => l.StartsWith('-')))
            {
                var path = line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];
                var synced = await git.RunAsync(pending.RepoPath, ["submodule", "update", "--init", "--", path], ct);
                if (!synced.Ok)
                {
                    return new GitResult(false, synced.ExitCode, result.Output + synced.Output);
                }
            }
        }

        if (pending.Action == "worktree_add" && result.Ok)
        {
            // A new worktree has empty submodules; init them at their pinned commits so the folder builds.
            var newPath = pending.WorktreePath!;
            var submodules = await git.RunAsync(newPath, ["submodule", "update", "--init", "--recursive"], ct);
            if (!submodules.Ok)
            {
                return new GitResult(false, submodules.ExitCode, result.Output + submodules.Output);
            }

            // The superproject's branch rule needs every submodule on the same branch, so each gets it at its pinned commit.
            if (!string.IsNullOrWhiteSpace(pending.Branch))
            {
                var branches = await CreateSubmoduleBranchesAsync(newPath, pending.Branch, ct);
                if (!branches.Ok)
                {
                    return new GitResult(false, branches.ExitCode, result.Output + branches.Output);
                }
            }
        }

        if (pending.Action == "merge" && !result.Ok)
        {
            // git prints CONFLICT lines only; the unmerged paths need their own call.
            var unmerged = await git.RunAsync(pending.RepoPath, ["diff", "--name-only", "--diff-filter=U"], ct);
            if (pending.AbortOnFailure)
            {
                _ = await git.RunAsync(pending.RepoPath, ["merge", "--abort"], ct);
            }

            if (unmerged.Ok && unmerged.Output.Trim().Length > 0)
            {
                return new GitResult(false, result.ExitCode, result.Output + Strings.Get("MergeConflictedPaths") + unmerged.Output);
            }
        }

        return result;
    }

    // Before a worktree with submodules is removed, each initialized submodule must have no changes and nothing unpushed.
    // Returns the refusal (null when safe), whether the worktree has any submodule entries, and whether any is initialized.
    private async Task<(GitResult? Refusal, bool HasSubmodules, bool AnyInitialized)> CheckSubmodulesCleanAsync(string worktreePath, CancellationToken ct)
    {
        var listed = await git.RunAsync(worktreePath, ["submodule", "status", "--recursive"], ct);
        if (!listed.Ok)
        {
            return (null, false, false);
        }

        var hasSubmodules = listed.Output.Trim().Length > 0;

        var paths = listed.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2 && !parts[0].StartsWith('-')) // "-" means not initialized: no checkout to inspect
            .Select(parts => parts[1])
            .ToList();

        foreach (var sub in paths)
        {
            var subPath = Path.Combine(worktreePath, sub);
            var changes = await git.RunAsync(subPath, ["status", "--porcelain"], ct);
            var unpushed = await git.RunAsync(subPath, ["log", "--branches", "--not", "--remotes", "--oneline"], ct);
            if (changes.Output.Trim().Length > 0 || unpushed.Output.Trim().Length > 0)
            {
                return (new GitResult(false, -1, Strings.Format("WorktreeSubmoduleNotClean", sub)), hasSubmodules, true);
            }
        }

        return (null, hasSubmodules, paths.Count > 0);
    }

    // The VS Code action and arguments for an approved write, or null when the write stays on git.exe (push, pull, create_branch).
    // Each argument comes from the approved git arguments, so VS Code runs the same paths, message and branch.
    private static (string Action, IReadOnlyDictionary<string, object?> Arguments)? VsCodeRoute(PendingWrite pending)
    {
        var args = pending.Arguments;
        if (pending.Action == "delete_branch" && args.Count > 1 && args[1] == "-D")
        {
            return null; // The VS Code delete is non-force only, so a force delete stays on git.exe.
        }

        return pending.Action switch
        {
            "stage" => ("gitStage", new Dictionary<string, object?> { ["paths"] = args.Skip(2).ToArray() }),        // add -- <paths>
            "commit" => ("gitCommit", new Dictionary<string, object?> { ["message"] = args[2] }),                   // commit -m <message>
            "switch" => ("gitSwitch", new Dictionary<string, object?> { ["branch"] = args[1] }),                    // switch <branch>
            "delete_branch" => ("gitDeleteBranch", new Dictionary<string, object?> { ["branch"] = args[2] }),       // branch -d <branch>
            "stash_push" => ("gitStashPush", new Dictionary<string, object?>()),                                    // stash push
            "stash_pop" => ("gitStashPop", new Dictionary<string, object?>()),                                      // stash pop
            "stash_apply" => ("gitStashApply", new Dictionary<string, object?>()),                                  // stash apply
            _ => null,
        };
    }

    // Runs each step in order, logging each command. The first refused or failed step stops the sequence.
    private async Task<GitResult> RunSequenceAsync(PendingSequence sequence, CancellationToken ct, string? chatId = null)
    {
        var log = new StringBuilder();
        foreach (var path in sequence.WorktreePaths ?? [])
        {
            if (_owners?.IsActive(path) == true && _owners.OwnerOf(path) != chatId)
            {
                return new GitResult(false, -1, Strings.Format("WorktreeOwnerActive", path));
            }
        }

        if (sequence.Snapshot is { } snapshot)
        {
            var fresh = (await CleanupScanner.ScanAsync(git, snapshot.RepoPath, snapshot.BaseBranch, ct, _owners, chatId)).Worktrees
                .ToDictionary(w => w.Path, WorktreeFingerprint.Of, StringComparer.OrdinalIgnoreCase);
            foreach (var (path, print) in snapshot.Fingerprints)
            {
                if (!fresh.TryGetValue(path, out var now) || now != print)
                {
                    return new GitResult(false, -1, Strings.Format("CleanupChangedSincePlan", path));
                }
            }
        }

        if (sequence.PlannedState is { } planned && await ReadStateAsync(sequence.Steps[0].RepoPath, ct) != planned)
        {
            return new GitResult(false, -1, Strings.Get("HeadMovedBeforeConfirm"));
        }

        // Each step may carry the state it was planned on; a step whose repo moved since planning refuses the whole sequence before any runs.
        foreach (var guarded in sequence.Steps.Where(s => s.PlannedState is not null))
        {
            if (await ReadStateAsync(guarded.RepoPath, ct) != guarded.PlannedState)
            {
                return new GitResult(false, -1, Strings.Get("HeadMovedBeforeConfirm"));
            }
        }

        // Remote-delete steps carry the branch and the ref it must already be merged into. All are checked before any delete runs.
        foreach (var check in sequence.Steps.Where(s => s.MergedInto is not null && s.Action != "delete_branch"))
        {
            if (!await IsAncestorAsync(check.RepoPath, check.Action == "delete_branch" ? check.Branch! : RemoteRef(check.Branch!), check.MergedInto!, ct))
            {
                return new GitResult(false, -1, Strings.Format("BranchNotMergedBeforeConfirm", check.Branch!, check.MergedInto!));
            }
        }

        foreach (var step in sequence.Steps)
        {
            log.Append("$ ").Append(step.Description).Append('\n');
            if (step.OnOrigin is { } pointer && await PointerNotOnOriginAsync(pointer, ct) is { } notOnOrigin)
            {
                log.Append(notOnOrigin).Append('\n');
                return new GitResult(false, -1, log.ToString());
            }

            if (await RefusalAsync(step, ct) is { } refusal)
            {
                log.Append(Strings.Format("RulesChangedBeforeConfirm", refusal)).Append('\n');
                return new GitResult(false, -1, log.ToString());
            }

            if (await BaseChangedAsync(step, ct))
            {
                log.Append(Strings.Get("BaseChangedBeforeConfirm")).Append('\n');
                return new GitResult(false, -1, log.ToString());
            }

            // A local branch delete is checked just before it runs: an earlier merge in this sequence may have made it an ancestor.
            if (step.Action == "delete_branch" && step.MergedInto is not null && !await IsAncestorAsync(step.RepoPath, step.Branch!, step.MergedInto, ct))
            {
                log.Append(Strings.Format("BranchNotMergedBeforeConfirm", step.Branch!, step.MergedInto)).Append('\n');
                return new GitResult(false, -1, log.ToString());
            }

            var result = await RunWriteAsync(step, ct);
            log.Append(result.Output);
            if (!result.Ok)
            {
                return new GitResult(false, result.ExitCode, log.ToString());
            }

            if (!result.Output.EndsWith('\n'))
            {
                log.Append('\n');
            }
        }

        return new GitResult(true, 0, log.ToString());
    }

    // The refusal message when the rules now refuse a planned write, or null. A write waived at plan time is not checked again.
    private async Task<string?> RefusalAsync(PendingWrite pending, CancellationToken ct)
    {
        var rulesPath = pending.RulesPath ?? pending.RepoPath;
        if (pending.Overridden || rules?.For(rulesPath) is not { } source || source.Rules.IsEmpty)
        {
            return null;
        }

        var current = RuleGuard.NeedsCurrentBranch(pending.Action, pending.Branch) ? await CurrentBranchAsync(rulesPath, ct) : null;
        return RuleGuard.Check(source.Rules, pending.Action, pending.Branch, current)?.Message;
    }

    // True when the write was planned Low but now changes the base folder's branch: the base moved, or the folder became the base.
    private async Task<bool> BaseChangedAsync(PendingWrite pending, CancellationToken ct) =>
        !pending.RequiresHigh && await _base.NeedsHighAsync(pending.RepoPath, pending.Action, pending.Branch, ct);

    // The checked-out branch, or null when git cannot say (a detached HEAD reports "HEAD", which no rule names).
    private async Task<string?> CurrentBranchAsync(string repoPath, CancellationToken ct)
    {
        var result = await git.RunAsync(repoPath, ["rev-parse", "--abbrev-ref", "HEAD"], ct);
        var text = result.Output.Trim();
        return result.Ok && text.Length > 0 && !text.Contains('\n') ? text : null;
    }

    public static IReadOnlyList<string> BuildArguments(string action, IReadOnlyList<string>? paths, string? message, string? branch, string? pushRef = null, string? path = null, string? mergedInto = null, string? from = null)
    {
        switch (action)
        {
            case "stage":
                RequireItems(paths, Strings.Get("StageNeedsPath"));
                return ["add", "--", .. paths!];
            case "commit":
                if (string.IsNullOrWhiteSpace(message))
                {
                    throw new ArgumentException(Strings.Get("CommitNeedsMessage"), nameof(message));
                }

                return ["commit", "-m", message!];
            case "pull":
                return ["pull"];
            case "push":
                if (pushRef is not null)
                {
                    if (!string.IsNullOrWhiteSpace(branch))
                    {
                        throw new ArgumentException(Strings.Get("PushRefWithBranch"), nameof(pushRef));
                    }

                    return ["push", "origin", PushRefspec(pushRef)];
                }

                return string.IsNullOrWhiteSpace(branch) ? ["push"] : ["push", "origin", branch!];
            case "fetch":
                RequireText(branch, Strings.Get("FetchNeedsBranch"));
                return ["fetch", "origin", branch!];
            case "create_branch":
                RequireText(branch, Strings.Get("CreateBranchNeedsName"));
                return ["switch", "-c", branch!];
            case "delete_branch":
                RequireText(branch, Strings.Get("DeleteBranchNeedsName"));
                // -D only with mergedInto, after the ancestor check in PlanAsync and ConfirmAsync.
                return mergedInto is null ? ["branch", "-d", branch!] : ["branch", "-D", branch!];
            case "worktree_add":
                RequireText(path, Strings.Get("WorktreePathNeeded"));
                if (string.IsNullOrWhiteSpace(branch))
                {
                    RequireText(from, Strings.Get("WorktreeDetachNeedsFrom"));
                    return ["worktree", "add", "--detach", path!, from!];
                }
                return from is null ? ["worktree", "add", "--no-track", "-b", branch!, path!] : ["worktree", "add", "--no-track", "-b", branch!, path!, from];
            case "worktree_remove":
                RequireText(path, Strings.Get("WorktreePathNeeded"));
                return ["worktree", "remove", path!];
            case "switch":
                RequireText(branch, Strings.Get("SwitchNeedsName"));
                return ["switch", branch!];
            case "stash_push":
                return ["stash", "push"];
            case "stash_pop":
                return ["stash", "pop"];
            case "stash_apply":
                return ["stash", "apply"];
            case "merge":
                // branch is the ref to merge in. The rule checks the current branch, which is the merge target.
                RequireText(branch, Strings.Get("MergeNeedsSource"));
                return ["merge", "--no-ff", "--no-edit", branch!];
            case "reset":
                // --keep moves the branch to the ref and refuses when local changes would be overwritten. It never discards them.
                if (string.IsNullOrWhiteSpace(branch) || !IsValidRefName(branch))
                {
                    throw new ArgumentException(Strings.Get("ResetNeedsRef"), nameof(branch));
                }

                return ["reset", "--keep", branch];
            case "merge_abort":
                return ["merge", "--abort"];
            default:
                throw new ArgumentException(Strings.Format("UnknownWriteActionName", action), nameof(action));
        }
    }

    private static void RequireItems(IReadOnlyList<string>? items, string message)
    {
        if (items is null || items.Count == 0)
        {
            throw new ArgumentException(message);
        }
    }

    private static void RequireText(string? text, string message)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException(message);
        }
    }

    private static string Quote(string argument) =>
        argument.Any(char.IsWhiteSpace) ? "\"" + argument + "\"" : argument;
}

/// <summary>Runs git.exe with an argument list (no shell), capturing stdout and stderr through the shared Common runner.</summary>
public sealed class ProcessGitRunner : IGitRunner
{
    // git is looked up once: PATH, the standard Git for Windows folders, then the Program Files trees.
    private static readonly Lazy<string> GitPath = new(() =>
        ExecutableLocator.Find(
            "git.exe",
            Environment.GetEnvironmentVariable("PATH"),
            File.Exists,
            [@"C:\Program Files\Git\cmd", @"C:\Program Files\Git\bin"],
            [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)])
        ?? "git");

    // Commands that talk to a remote or run hooks get a longer ceiling; reads and local index changes get a short one.
    private static readonly HashSet<string> LongCommands = ["push", "pull", "fetch", "clone", "commit", "merge"];

    public static TimeSpan TimeoutFor(IReadOnlyList<string> arguments) =>
        arguments.Count > 0 && LongCommands.Contains(arguments[0]) ? TimeSpan.FromMinutes(10) : TimeSpan.FromMinutes(2);

    public async Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var result = await CommandRunner.RunAsync(
            new CommandRequest
            {
                FileName = GitPath.Value,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                // Never wait on a credential prompt, and stop a call that goes silent (no tty to answer it).
                Environment = new Dictionary<string, string?> { ["GIT_TERMINAL_PROMPT"] = "0" },
                NoOutputTimeout = TimeSpan.FromMinutes(5),
                Timeout = TimeoutFor(arguments),
            }, ct);
        AiDevHelpers.Common.CallTimingLog.Record(
            $"git {(arguments.Count > 0 ? arguments[0] : string.Empty)}",
            System.Diagnostics.Stopwatch.GetElapsedTime(started),
            $"exit={result.ExitCode} timedOut={result.TimedOut}");
        if (!result.Launched)
        {
            throw new InvalidOperationException(Strings.Get("CouldNotStartGit"));
        }

        var output = result.StdOut + result.StdErr;
        if (result.TimedOut)
        {
            output = Strings.Get("GitTimedOut") + output;
        }

        return new GitResult(result.Success, result.ExitCode, output);
    }
}
