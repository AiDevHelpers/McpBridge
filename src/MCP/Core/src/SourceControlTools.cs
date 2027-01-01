using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Bridge;
using AiDevHelpers.Common;
using AiDevHelpers.Common.Processes;
using AiDevHelpers.Helpers.ModelServerHelper;
using AiDevHelpers.Helpers.SourceControlHelper;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Git status and diff run at once. Writes are two-step: git_plan shows the command, git_confirm runs it.</summary>
/// <summary>Runs an approved git_confirm write in the open VS Code window for its folder. Null when no VS Code window has the folder open.</summary>
internal sealed class VsCodeGitRouter : IVsCodeWriteRouter
{
    public async Task<GitResult?> TryRunAsync(string repoPath, string vsCodeAction, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var full = Path.GetFullPath(repoPath);
        if (!SourceControlTools.IsVsCodeOpen(full))
        {
            return null;
        }

        var values = new Dictionary<string, object?>(arguments) { ["repoPath"] = full };
        var reply = await SourceControlTools.Bridge.CallRawAsync(vsCodeAction, values, full, ct, ide: "VsCode");

        using var doc = JsonDocument.Parse(reply);
        var root = doc.RootElement;
        if (root.TryGetProperty("ok", out var ok) && ok.GetBoolean())
        {
            var result = root.TryGetProperty("result", out var r) ? r.GetRawText() : "{}";
            return new GitResult(true, 0, result);
        }

        // An empty error makes the service report the failure itself (no git.exe fallback).
        var error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        return new GitResult(false, -1, error ?? string.Empty);
    }
}

[ToolCategory("git")]
[McpServerToolType]
internal sealed class SourceControlTools
{
    private static IIdeBridge? s_bridge;

    /// <summary>
    /// The IDE bridge the VS Code git paths use. These tools are static and share one git service, so the bridge is bound once at the
    /// composition root instead of being injected per call.
    /// </summary>
    internal static void BindBridge(IIdeBridge bridge) => s_bridge = bridge;

    internal static IIdeBridge Bridge => s_bridge ?? throw new InvalidOperationException(Strings.Get("IdeBridgeNotBound"));

    /// <summary>Chats this server has seen, by MCP session id. A chat counts as active until this server restarts; a closed chat is not detected yet.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> SeenChats = new(StringComparer.Ordinal);

    /// <summary>Which chat opened each worktree. Cleanup refuses a worktree whose chat is active.</summary>
    internal static readonly WorktreeOwners Owners = new(chat => SeenChats.ContainsKey(chat));

    private static readonly SourceControlService Service = new(new ProcessGitRunner(), new AiDevHelpers.Common.FileRepoRulesSource(), new VsCodeGitRouter(), MachineWorktreeRoot, Owners, new IdeSwitchCloser(() => Bridge));

    /// <summary>The session that planned each git token. A token confirms only in the session that planned it; tokens are in memory, so a restart refuses them as unknown.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> TokenOwners = new(StringComparer.Ordinal);

    internal static void BindToken(string token, string? sessionId) => TokenOwners[token] = sessionId ?? string.Empty;

    /// <summary>The refusal when a token was planned in another session, or null when this session may confirm it.</summary>
    internal static string? OwnerRefusal(string token, string? sessionId) =>
        TokenOwners.TryGetValue(token, out var owner) && owner != (sessionId ?? string.Empty) ? Strings.Get("TokenOtherSession") : null;

    private static string? SessionOf(RequestContext<CallToolRequestParams>? context)
    {
        var session = context?.Server?.SessionId;
        if (session is not null)
        {
            NoteChat(session);
        }

        return session;
    }

    /// <summary>Marks a chat as seen by this server, so it counts as active.</summary>
    internal static void NoteChat(string session) => SeenChats.TryAdd(session, 0);

    /// <summary>The chat's MCP session has ended: it no longer counts as active, so its worktrees can be cleaned up.</summary>
    internal static void ForgetChat(string session) => SeenChats.TryRemove(session, out _);

    /// <summary>
    /// The refusal when a worktree to remove is owned by a different chat that is still active, or null when the caller may remove it.
    /// A chat may remove its own worktree; a worktree with no recorded owner, or an owner that ended, is not held.
    /// </summary>
    internal static string? WorktreeRemoveOwnerRefusal(IEnumerable<string> paths, string? session)
    {
        foreach (var path in paths)
        {
            var owner = Owners.OwnerOf(path);
            if (owner is not null && owner != session && Owners.IsActive(path))
            {
                return Json(new { ok = false, error = Strings.Format("WorktreeOwnerActive", path) });
            }
        }

        return null;
    }

    /// <summary>True when a worktree_add names a folder and a branch or a start ref, so the second-worktree hold can judge it. Otherwise the service reports the missing argument.</summary>
    internal static bool WorktreeAddHasEnoughArguments(string? path, string? branch, string? from) =>
        !string.IsNullOrWhiteSpace(path) && (!string.IsNullOrWhiteSpace(branch) || !string.IsNullOrWhiteSpace(from));

    /// <summary>A reply that holds a second worktree_add while this chat has an open worktree, or null when it may be planned.</summary>
    internal static string? SecondWorktreeRefusalReply(string? session, bool approved)
    {
        if (session is null || Owners.SecondWorktreeRefusal(session, approved, Directory.Exists) is not { } existing)
        {
            return null;
        }

        return Json(new { ok = false, needs_chat_approval = true, existing_worktree = existing, error = Strings.Format("SecondWorktreeNeedsChatYes", existing) });
    }

    private static void BindPlannedToken(string reply, RequestContext<CallToolRequestParams>? context)
    {
        using var doc = JsonDocument.Parse(reply);
        if (doc.RootElement.TryGetProperty("token", out var token) && token.ValueKind == JsonValueKind.String)
        {
            BindToken(token.GetString()!, SessionOf(context));
        }
    }

    // The machine default for new worktrees, from the global settings file. Read on each plan so a change applies at once.
    private static string? MachineWorktreeRoot()
    {
        var text = new AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsResolver(AiDevHelpers.Helpers.ConfigHelper.Settings.SettingsLocations.Global(), null)
            .GlobalText(AiDevHelpers.Helpers.ConfigHelper.Settings.SettingKeys.WorktreeRoot, string.Empty);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
    private static readonly GitHubService GitHub = new(new ProcessGhRunner());

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Branch, upstream, ahead and behind counts, and changed paths for a git repo folder.")]
    public static async Task<string> GitStatus(
        [Description("Repo folder, e.g. the folder that holds the .sln")] string repoPath,
        CancellationToken ct = default)
    {
        // Prefer the open VS Code window's git view when it has this folder; otherwise run git.exe.
        var viaVsCode = await TryVsCodeStatusAsync(repoPath, ct);
        if (viaVsCode is not null)
        {
            return viaVsCode;
        }

        var status = await Service.StatusAsync(repoPath, ct);
        return Json(new
        {
            ok = status.Error is null,
            branch = status.Branch,
            upstream = status.Upstream,
            ahead = status.Ahead,
            behind = status.Behind,
            changes = status.Changes.Select(c => new { path = c.Path, index = c.Index.ToString(), worktree = c.WorkTree.ToString() }),
            error = status.Error,
        });
    }

    // Returns the VS Code reply for this folder, or null when no VS Code instance has it open.
    private static async Task<string?> TryVsCodeStatusAsync(string repoPath, CancellationToken ct)
    {
        var full = Path.GetFullPath(repoPath);
        if (!IsVsCodeOpen(full))
        {
            return null;
        }

        return await Bridge.CallRawAsync("gitStatus", new { repoPath = full }, full, ct, ide: "VsCode");
    }

    // True when a running VS Code window has this folder open.
    internal static bool IsVsCodeOpen(string fullPath) => Bridge.ListRunning().Any(i =>
        string.Equals(i.Ide, "VsCode", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrEmpty(i.SolutionPath)
        && string.Equals(Path.GetFullPath(i.SolutionPath), fullPath, StringComparison.OrdinalIgnoreCase));

    [McpServerTool(ReadOnly = false, Destructive = false)]
    [SafeTool]
    [Description("Read only: whether a version tag is ready to release. tagOnOrigin: the tag is on origin. commitOnOrigin: its commit is on an origin branch (after a fetch). ready is true, false, or null when origin cannot be read. Changes nothing.")]
    public static async Task<string> GitReleaseReady(
        [Description("Repo folder")] string repoPath,
        [Description("Version tag, vX.Y.Z")] string tag)
    {
        var check = await Service.ReleaseReadyAsync(repoPath, tag);
        return Json(new { ok = true, tag = check.Tag, tagOnOrigin = check.TagOnOrigin, commitOnOrigin = check.CommitOnOrigin, ready = check.Ready });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Diff of the working tree (or the staged changes when staged is true), optionally for one path.")]
    public static async Task<string> GitDiff(
        [Description("Repo folder")] string repoPath,
        [Description("true for staged changes, false for unstaged")] bool staged = false,
        [Description("Optional: one path to diff")] string? path = null)
    {
        var result = await Service.DiffAsync(repoPath, staged, path);
        return Json(new { ok = result.Ok, output = result.Output });
    }

    [SafeTool]
    [Description("Plan a git write and return its exact command and a token. Nothing runs until git_confirm. " +
                 "action: stage, commit, pull, push, create_branch, delete_branch, switch, stash_push, stash_pop, stash_apply, merge, merge_abort, worktree_add, worktree_remove, reset (branch = ref, reset --keep, High), delete_remote_branches (branches = list, mergedInto required, one High approval), delete_branches (local branches = list, mergedInto required, one approval)." +
                 "sequence: several of those actions under one token, e.g. [stage, commit, push]; they run in order at git_confirm " +
                 "and the first failure stops the rest. A push or merge on a checked-out branch that is behind origin first merges origin's branch (the plan fetches it and shows the step); a conflict is aborted and nothing later runs. action safe_switch changes branch (branch = target) without losing work: it closes the Visual Studio solution, commits changed files, merges the current branch into the main checkout's branch, switches, merges that branch into the target when it lacks it, and reopens the solution. Give action or sequence, not both. paths, message and branch go to each step that needs them. With initialized submodules, commit, push and merge also run in each submodule first, on the same branch name, and the moved pointers are committed; every submodule must be on the superproject's branch. pin_submodules puts each submodule on the superproject's branch.")]
    public static async Task<string> PlanGit(
        [Description("Repo folder")] string repoPath,
        [Description("One of the write actions above (leave out when sequence is given)")] string action = "",
        [Description("Paths, for stage")] string[]? paths = null,
        [Description("Commit message, for commit. For worktree_remove: the message that commits a submodule's uncommitted work, which is then pushed before the worktree is removed.")] string? message = null,
        [Description("Branch name, for push, create_branch, delete_branch and switch; the ref to merge in, for merge")] string? branch = null,
        [Description("Write actions to run in order under one token, e.g. stage, commit, push")] string[]? sequence = null,
        [Description("Destination for push: a branch name (pushes HEAD there) or source:destination. Not with branch.")] string? pushRef = null,
        [Description("Folder, for worktree_add and worktree_remove (a linked worktree of this repo)")] string? path = null,
        [Description("Branch that must already be merged into this ref, for delete_branch. Makes the delete a force delete (-D) after an ancestor check. Also required by delete_remote_branches.")] string? mergedInto = null,
        [Description("Remote branches to delete on origin, for delete_remote_branches. Each must be merged into mergedInto. One approval covers the whole list.")] string[]? branches = null,
        [Description("Ref to merge in, for a merge step in a sequence. branch is not used for merge steps.")] string? mergeRef = null,
        [Description("Version tag name vX.Y.Z, for tag and push_tag")] string? tagName = null,
        [Description("Revision to tag, for tag. Default HEAD.")] string? rev = null,
        [Description("Start ref for worktree_add: the new branch starts at this ref. Default: the HEAD of the folder it is planned from.")] string? from = null,
        [Description("For merge: fast-forward only (git merge --ff-only). Refused when the branch has diverged, so no merge commit is made.")] bool ffOnly = false,
        [Description("For worktree_remove: force the removal even with uncommitted changes, including submodule edits. Asks at High.")] bool force = false,
        CancellationToken ct = default)
    {
        if (action == "tag")
        {
            var tag = await Service.PlanTagAsync(repoPath, tagName ?? string.Empty, rev ?? "HEAD", message ?? string.Empty, ct);
            return Json(new { ok = true, token = tag.Token, action = tag.Action, command = tag.Description });
        }

        if (action == "push_tag")
        {
            var pushTag = await Service.PlanPushTagAsync(repoPath, tagName ?? string.Empty, ct);
            return Json(new { ok = true, token = pushTag.Token, action = pushTag.Action, command = pushTag.Description });
        }

        var hasSequence = sequence is { Length: > 0 };
        var hasAction = !string.IsNullOrWhiteSpace(action);
        if (action is not ("delete_remote_branches" or "delete_branches") && hasSequence == hasAction)
        {
            return Json(new { ok = false, error = Strings.Get("SequenceChoice") });
        }

        try
        {
            if (action == "delete_branches")
            {
                var localBatch = await Service.PlanLocalDeletesAsync(repoPath, branches ?? [], mergedInto, ct);
                return Json(new { ok = true, token = localBatch.Token, sequence = branches, command = localBatch.Description });
            }

            if (action == "delete_remote_branches")
            {
                var batch = await Service.PlanRemoteDeletesAsync(repoPath, branches ?? [], mergedInto, ct);
                return Json(new { ok = true, token = batch.Token, sequence = branches, command = batch.Description });
            }

            if (action == "safe_switch")
            {
                var safeSwitch = await Service.PlanSafeSwitchAsync(repoPath, branch ?? string.Empty, ct);
                return Json(new { ok = true, token = safeSwitch.Token, action, command = safeSwitch.Description });
            }

            // With initialized submodules, commit, push and merge cover them too, each on the superproject's branch (see
            // SourceControlService.Sync). pin_submodules puts each submodule on the superproject's branch.
            if (!hasSequence && pushRef is null && action is "commit" or "push" or "merge" or "pin_submodules"
                && (action == "pin_submodules" || await Service.HasSyncedSubmodulesAsync(repoPath, ct)))
            {
                if (ffOnly && action == "merge")
                {
                    // A submodule merge makes merge commits of its own; a fast-forward-only superproject merge cannot move them.
                    return Json(new { ok = false, error = Strings.Get("FfOnlyWithSubmodules") });
                }

                var synced = action switch
                {
                    "commit" => await Service.PlanSyncCommitAsync(repoPath, message ?? string.Empty, ct),
                    "push" => await Service.PlanSyncPushAsync(repoPath, branch, ct),
                    "merge" => await Service.PlanSyncMergeAsync(repoPath, branch ?? mergeRef ?? string.Empty, ct),
                    _ => await Service.PlanSyncPinAsync(repoPath, branch, ct),
                };
                return PlannedJson(synced.Uncommitted, new() { ["ok"] = true, ["token"] = synced.Token, ["sequence"] = synced.Steps.Select(s => s.Action).ToArray(), ["command"] = synced.Description });
            }

            if (hasSequence)
            {
                var planned = await Service.PlanSequenceAsync(repoPath, sequence!, paths, message, branch, ct, pushRef, mergeRef);
                return PlannedJson(planned.Uncommitted, new() { ["ok"] = true, ["token"] = planned.Token, ["sequence"] = sequence, ["command"] = planned.Description });
            }

            // worktree_remove with a message is planned as a sequence: submodule work is committed and pushed first, then the worktree goes.
            if (action == "worktree_remove" && !string.IsNullOrWhiteSpace(message))
            {
                var removal = await Service.PlanWorktreeRemoveAsync(repoPath, path ?? string.Empty, message, ct);
                return Json(new { ok = true, token = removal.Token, action, command = removal.Description });
            }

            var pending = await Service.PlanAsync(repoPath, action!, paths, message, branch, ct, pushRef, path, mergedInto, from, ffOnly, force);
            return PlannedJson(pending.Uncommitted, new() { ["ok"] = true, ["token"] = pending.Token, ["action"] = pending.Action, ["command"] = pending.Description });
        }
        catch (ArgumentException ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    /// <summary>True when a confirm call would run a delete or a forced push (git or gh). The gate asks at High for these.</summary>
    internal static bool ConfirmNeedsHigh(string? toolName, string argumentsJson)
    {
        if (toolName != "git_confirm")
        {
            return false;
        }

        var token = ApprovalGate.StringArgument(argumentsJson, "token");
        return Service.IsDestructive(token) || GitHubTools.Writes.IsDestructive(token);
    }

    /// <summary>For a confirm call: the exact command its token will run (git or gh), so the approval prompt can show it. Null for any other call or an unknown token.</summary>
    internal static string? ConfirmCommand(string? toolName, string argumentsJson)
    {
        if (toolName != "git_confirm")
        {
            return null;
        }

        var token = ApprovalGate.StringArgument(argumentsJson, "token");
        return Service.Describe(token) ?? GitHubTools.Writes.Describe(token);
    }

    public static async Task<string> ConfirmGit(
        [Description("Token returned by git_plan")] string token,
        string? chatId = null)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var result = await Service.ConfirmAsync(token, chatId: chatId);
        AiDevHelpers.Common.CallTimingLog.Record("git_confirm", System.Diagnostics.Stopwatch.GetElapsedTime(started), $"ok={result.Ok} exit={result.ExitCode}");
        return Json(new { ok = result.Ok, exitCode = result.ExitCode, output = result.Output });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Plan a write in git or gh and return its exact command and a token. Nothing runs until git_confirm. " +
                 "tool: git or gh. git: action or sequence (stage, commit, pull, fetch, push, create_branch, delete_branch, switch, stash_push, stash_pop, stash_apply, merge, merge_abort, worktree_add, worktree_remove). " +
                 "gh: group and action (pr, issue, run, workflow, release, repo or label; for example pr create, pr comment, pr merge). " +
                 "Each argument goes to the steps that need it.")]
    public static async Task<string> GitPlan(
        [Description("git or gh")] string tool,
        [Description("Repo folder")] string repoPath,
        [Description("git: one of the write actions (leave out when sequence is given). gh: the write, for example create, comment or merge")] string action = "",
        [Description("gh: pr, issue, run, workflow, release, repo or label")] string group = "",
        [Description("git: paths, for stage")] string[]? paths = null,
        [Description("git: commit message, for commit")] string? message = null,
        [Description("git: branch name, or the ref to merge in, for merge")] string? branch = null,
        [Description("git: write actions to run in order under one token")] string[]? sequence = null,
        [Description("git: push destination (a branch, source:destination, or :branch to delete it on origin)")] string? pushRef = null,
        [Description("git: folder, for worktree_add and worktree_remove")] string? path = null,
        [Description("git: branch that must already be merged, for delete_branch (force delete after an ancestor check) and delete_remote_branches")] string? mergedInto = null,
        [Description("git: remote branches to delete on origin, for delete_remote_branches. One approval covers the list.")] string[]? branches = null,
        [Description("git: ref to merge in, for a merge step in a sequence. branch is not used for merge steps.")] string? mergeRef = null,
        [Description("git: for merge, fast-forward only (git merge --ff-only). Refused when the branch has diverged.")] bool ffOnly = false,
        [Description("git: for worktree_remove, force the removal even with uncommitted changes, including submodule edits. Asks at High.")] bool force = false,
        [Description("gh: pull request, issue or run number")] int? number = null,
        [Description("gh: title, for create and edit")] string? title = null,
        [Description("gh: body text, for create, edit and comment")] string? body = null,
        [Description("gh: base branch, for pr create")] string? baseBranch = null,
        [Description("gh: head branch, for pr create")] string? headBranch = null,
        [Description("gh: merge, squash or rebase, for pr merge")] string? method = null,
        [Description("gh: workflow, release tag or label name")] string? name = null,
        [Description("gh: branch a workflow runs on")] string? gitRef = null,
        [Description("gh: branch or commit a release tag is cut from")] string? target = null,
        [Description("gh: description, for repo edit and label create or edit")] string? description = null,
        [Description("gh: comma-separated topics, for repo edit")] string? topics = null,
        [Description("gh: six hex digits, for label create or edit")] string? color = null,
        [Description("gh: new name, for label edit")] string? newName = null,
        [Description("git: version tag name vX.Y.Z, for tag and push_tag")] string? tagName = null,
        [Description("git: revision to tag, for tag. Default HEAD.")] string? rev = null,
        [Description("gh: workflow inputs as key and value, for workflow run. A tag input makes the run High.")] Dictionary<string, string>? inputs = null,
        [Description("git: start ref for worktree_add. The new branch starts there.")] string? from = null,
        [Description("git: set true only after the person says yes in chat to a second open worktree for this chat, or when the person's standing yes covers the unit worktrees of an approved plan")] bool secondWorktreeApproved = false,
        CancellationToken ct = default,
        RequestContext<CallToolRequestParams>? context = null)
    {
        if (tool == "git")
        {
            var session = SessionOf(context);
            if (action == "worktree_add" && WorktreeAddHasEnoughArguments(path, branch, from) && SecondWorktreeRefusalReply(session, secondWorktreeApproved) is { } held)
            {
                return held;
            }

            if (action == "worktree_remove" && path is not null && WorktreeRemoveOwnerRefusal([Path.GetFullPath(Path.Combine(repoPath, path))], session) is { } owned)
            {
                return owned;
            }

            var reply = await PlanGit(repoPath, action, paths, message, branch, sequence, pushRef, path, mergedInto, branches, mergeRef, tagName, rev, from, ffOnly, force, ct);
            BindPlannedToken(reply, context);
            return reply;
        }

        if (tool == "gh")
        {
            return await GitHubTools.GhPlan(repoPath, group, action, number, title, body, baseBranch, headBranch, method, name, gitRef, target, description, topics, color, newName, inputs, ct);
        }

        return Json(new { ok = false, error = Strings.Get("PlanToolUnknown") });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Read only: the linked worktrees of a repo for branch cleanup, each with its branch, state, prunable flag, owner (and whether that chat is active), and submodule state (dirty, branch, unpushed commits, pointer mismatch). Changes nothing.")]
    public static async Task<string> CleanupScan(
        [Description("Repo folder")] string repoPath,
        [Description("Base branch that cleanup merges into. Default wip.")] string baseBranch = "wip",
        CancellationToken ct = default,
        RequestContext<CallToolRequestParams>? context = null)
    {
        var session = SessionOf(context);
        var scan = await Service.ScanCleanupAsync(repoPath, baseBranch, session, ct);
        return CleanupScanReply(scan);
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Plan a branch cleanup of the given linked worktrees: publish dirty submodules, merge into the base, remove each worktree and delete its branch. One token covers every accepted worktree; run it with git_confirm. Refused worktrees (main checkout, locked, detached, prunable, unmerged, unpushed submodule commits, owned by another active chat) are listed and left out. Nothing runs until git_confirm.")]
    public static async Task<string> CleanupPlan(
        [Description("Repo folder")] string repoPath,
        [Description("Linked worktree folders to clean up")] string[] worktrees,
        [Description("Base branch that cleanup merges into. Default wip.")] string baseBranch = "wip",
        CancellationToken ct = default,
        RequestContext<CallToolRequestParams>? context = null)
    {
        var session = SessionOf(context);
        var outcome = await Service.PlanCleanupAsync(repoPath, worktrees, baseBranch, ct, session);
        return CleanupPlanReply(outcome, session);
    }

    internal static string CleanupScanReply(CleanupScan scan) => Json(new
    {
        ok = true,
        worktrees = scan.Worktrees.Select(w => new
        {
            path = w.Path,
            branch = w.Branch,
            detached = w.Detached,
            locked = w.Locked,
            prunable = w.Prunable,
            dirty = w.Dirty,
            top_level_dirty = w.TopLevelDirty,
            merged_into_base = w.MergedIntoWip,
            head = w.Head,
            owner = w.Owner,
            owner_active = w.OwnerActive,
            submodules = w.Submodules.Select(s => new
            {
                path = s.Path,
                depth = s.Depth,
                dirty = s.Dirty,
                branch = s.Branch,
                unpushed = s.Unpushed,
                pointer_mismatch = s.PointerMismatch,
                on_worktree_branch = s.OnWorktreeBranch,
            }),
        }),
    });

    internal static string CleanupPlanReply(CleanupOutcome outcome, string? chatId)
    {
        var refusals = outcome.Refusals.Select(r => new { target = r.Target, reason = r.Reason }).ToList();
        if (outcome.Sequence is not { } sequence)
        {
            return Json(new { ok = false, refusals });
        }

        BindToken(sequence.Token, chatId);
        return Json(new { ok = true, token = sequence.Token, description = sequence.Description, refusals });
    }

    /// <summary>Run a planned write, git or gh, by its token. Unknown tokens are refused by the git service.</summary>
    internal static Task<string> ConfirmToken(string token, CancellationToken ct, RequestContext<CallToolRequestParams>? context = null) =>
        GitHubTools.Writes.Knows(token) ? GitHubTools.GhConfirm(token, ct) : ConfirmGitInSession(token, SessionOf(context));

    private static async Task<string> ConfirmGitInSession(string token, string? sessionId)
    {
        if (OwnerRefusal(token, sessionId) is { } refusal)
        {
            return Json(new { ok = false, error = refusal });
        }

        var steps = Service.WorktreeStepsOf(token);
        if (WorktreeRemoveOwnerRefusal(steps.Where(s => s.Action == "worktree_remove").Select(s => s.Path), sessionId) is { } owned)
        {
            return owned;
        }

        var reply = await ConfirmGit(token, sessionId);
        using var doc = JsonDocument.Parse(reply);
        if (doc.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
        {
            foreach (var (action, path) in steps)
            {
                if (action == "worktree_add" && sessionId is not null)
                {
                    Owners.Record(path, sessionId);
                }
                else if (action == "worktree_remove")
                {
                    Owners.Forget(path);
                }
            }
        }

        return reply;
    }

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [SafeTool]
    [Description("Run a write planned by git_plan, once, for git or gh. The token is single use. A delete or a forced push asks the person at High before it runs.")]
    public static Task<string> GitConfirm(
        [Description("Token returned by git_plan")] string token,
        CancellationToken ct = default,
        RequestContext<CallToolRequestParams>? context = null) => ConfirmToken(token, ct, context);

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Status of each CI check of a pull request, read through the GitHub CLI (gh). Read only. " +
                 "bucket is pass, fail, pending, skipping or cancel. Use it instead of waiting in a loop.")]
    public static async Task<string> PrChecks(
        [Description("Repo folder")] string repoPath,
        [Description("Pull request number")] int pr,
        CancellationToken ct = default)
    {
        var result = await GitHub.ChecksAsync(repoPath, pr, ct);

        // The checks this repo's rules require (committed rules plus the cached live protection) that the pull request lacks.
        var root = AiDevHelpers.Common.RepoSettingsFile.FindRepoRootFromFolder(repoPath);
        var required = root is null ? [] : AiDevHelpers.Common.RepoRulesFile.Effective(root).RequiredChecks;
        var missing = result.Error is null ? RuleGuard.MissingChecks(required, result.Checks.Select(c => c.Name)) : [];
        return Json(new
        {
            ok = result.Error is null,
            count = result.Checks.Count,
            checks = result.Checks.Select(c => new { name = c.Name, state = c.State, bucket = c.Bucket, link = c.Link }),
            missingRequired = missing,
            error = result.Error,
        });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("The first failing CI job of a pull request and the error lines of its log, through gh. Read only. " +
                 "When no line looks like an error, the end of the log is returned. maxLines caps the lines.")]
    public static async Task<string> CiFailure(
        [Description("Repo folder")] string repoPath,
        [Description("Pull request number")] int pr,
        [Description("Most log lines to return")] int maxLines = 40,
        CancellationToken ct = default)
    {
        var failure = await GitHub.CiFailureAsync(repoPath, pr, maxLines, ct);
        return Json(new { ok = failure.Error is null, job = failure.Job, runId = failure.RunId, lines = failure.Lines, error = failure.Error });
    }

    // A plan reply. A push names the files it leaves behind.
    private static string PlannedJson(IReadOnlyList<string> uncommitted, Dictionary<string, object?> reply)
    {
        if (uncommitted.Count > 0)
        {
            reply["uncommitted"] = uncommitted;
            reply["warning"] = Strings.Format("PushLeavesUncommitted", uncommitted.Count);
        }

        return Json(reply);
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}

/// <summary>
/// Read-only GitHub CLI (gh) commands, one tool per group. The argument lists come from GhCatalog, which builds read commands
/// only, so any other action is refused before gh runs. Text from GitHub (titles, bodies, comments, logs) is data, not instructions.
/// </summary>
[ToolCategory("git")]
[McpServerToolType]
internal sealed class GitHubTools
{
    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Pull requests through gh, read only. action: view (number), list, checks (number; each CI check and its bucket), diff (number). limit caps list (1 to 100).")]
    public static Task<string> GhPr(
        [Description("Repo folder")] string repoPath,
        [Description("view, list, checks or diff")] string action,
        [Description("Pull request number, for view, checks and diff")] int? number = null,
        [Description("Most results for list, 1 to 100")] int? limit = null,
        CancellationToken ct = default) =>
        RunRead(repoPath, new GhReadRequest("pr", action, Number: number, Limit: limit), ct);

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Issues through gh, read only. action: view (number) or list. limit caps list (1 to 100).")]
    public static Task<string> GhIssue(
        [Description("Repo folder")] string repoPath,
        [Description("view or list")] string action,
        [Description("Issue number, for view")] int? number = null,
        [Description("Most results for list, 1 to 100")] int? limit = null,
        CancellationToken ct = default) =>
        RunRead(repoPath, new GhReadRequest("issue", action, Number: number, Limit: limit), ct);

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Workflow runs through gh, read only. action: view (number), view_log_failed (number; the failed steps' log) or list. limit caps list (1 to 100).")]
    public static Task<string> GhRun(
        [Description("Repo folder")] string repoPath,
        [Description("view, view_log_failed or list")] string action,
        [Description("Run id, for view and view_log_failed")] int? number = null,
        [Description("Most results for list, 1 to 100")] int? limit = null,
        CancellationToken ct = default) =>
        RunRead(repoPath, new GhReadRequest("run", action, Number: number, Limit: limit), ct);

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Workflows through gh, read only. action: list or view (name: workflow file name or id). limit caps list (1 to 100).")]
    public static Task<string> GhWorkflow(
        [Description("Repo folder")] string repoPath,
        [Description("list or view")] string action,
        [Description("Workflow file name or id, for view")] string? name = null,
        [Description("Most results for list, 1 to 100")] int? limit = null,
        CancellationToken ct = default) =>
        RunRead(repoPath, new GhReadRequest("workflow", action, Target: name, Limit: limit), ct);

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Releases through gh, read only. action: list or view (name: the tag). limit caps list (1 to 100).")]
    public static Task<string> GhRelease(
        [Description("Repo folder")] string repoPath,
        [Description("list or view")] string action,
        [Description("Release tag, for view")] string? name = null,
        [Description("Most results for list, 1 to 100")] int? limit = null,
        CancellationToken ct = default) =>
        RunRead(repoPath, new GhReadRequest("release", action, Target: name, Limit: limit), ct);

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("The repo through gh, read only. action: view.")]
    public static Task<string> GhRepo(
        [Description("Repo folder")] string repoPath,
        [Description("view")] string action,
        CancellationToken ct = default) =>
        RunRead(repoPath, new GhReadRequest("repo", action), ct);

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Labels through gh, read only. action: list. limit caps the results (1 to 100).")]
    public static Task<string> GhLabel(
        [Description("Repo folder")] string repoPath,
        [Description("list")] string action,
        [Description("Most results, 1 to 100")] int? limit = null,
        CancellationToken ct = default) =>
        RunRead(repoPath, new GhReadRequest("label", action, Limit: limit), ct);

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Search through gh, read only. action: repos, issues or prs. query is the search text (it may start with a dash). limit caps the results (1 to 100).")]
    public static Task<string> GhSearch(
        [Description("Repo folder")] string repoPath,
        [Description("repos, issues or prs")] string action,
        [Description("Search text")] string query,
        [Description("Most results, 1 to 100")] int? limit = null,
        CancellationToken ct = default) =>
        RunRead(repoPath, new GhReadRequest("search", action, Query: query, Limit: limit), ct);

    internal static readonly GhWriteService Writes = new(new ProcessGhRunner(), rules: new FileRepoRulesSource());

    [SafeTool]
    [Description("Plan a gh write and return its exact command and a token. Nothing runs until git_confirm. " +
                 "group and action: pr create, edit, comment, review_comment, review_request_changes, ready, close, reopen, merge; " +
                 "issue create, edit, comment, close, reopen; run rerun, cancel; workflow run, enable, disable; release create, edit, delete; " +
                 "repo edit (description and topics); label create, edit, delete. There is no approve and no gh api. " +
                 "merge needs number and method (merge, squash or rebase). Its head commit is pinned now, and git_confirm refuses the merge if the base or head has moved. " +
                 "A write on a protected branch, a release tag delete, or a write the repo's rules do not cover is refused until the user waives it.")]
    public static async Task<string> GhPlan(
        [Description("Repo folder")] string repoPath,
        [Description("pr, issue, run, workflow, release, repo or label")] string group,
        [Description("The write, for example create, comment or merge")] string action,
        [Description("Pull request, issue or run number")] int? number = null,
        [Description("Title, for create and edit")] string? title = null,
        [Description("Body text (release notes for a release), for create, edit and comment")] string? body = null,
        [Description("Base branch, for pr create")] string? baseBranch = null,
        [Description("Head branch, for pr create")] string? headBranch = null,
        [Description("merge, squash or rebase, for pr merge")] string? method = null,
        [Description("Workflow, release tag or label name")] string? name = null,
        [Description("Branch a workflow runs on, for workflow run")] string? gitRef = null,
        [Description("Branch or commit a release tag is cut from, for release create")] string? target = null,
        [Description("Description, for repo edit and label create or edit")] string? description = null,
        [Description("Comma-separated topics to add, for repo edit")] string? topics = null,
        [Description("Six hex digits, for label create or edit")] string? color = null,
        [Description("New name, for label edit")] string? newName = null,
        [Description("Workflow inputs as key and value, for workflow run")] Dictionary<string, string>? inputs = null,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(repoPath))
        {
            return Json(new { ok = false, error = Strings.Format("DevLoopFolderMissing", repoPath) });
        }

        try
        {
            var pending = await Writes.PlanAsync(repoPath, new GhWriteRequest(group, action, number, title, body, baseBranch, headBranch, method, name, gitRef, target, description, topics, color, newName, inputs), ct);
            return Json(new { ok = true, token = pending.Token, command = pending.Description });
        }
        catch (ArgumentException ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    [DangerousTool(DangerLevel.Low)]
    [Description("Run a gh write planned by gh_plan, once. The token is single use and expires after ten minutes. " +
                 "The write changes GitHub, usually in a way that cannot be undone.")]
    public static async Task<string> GhConfirm(
        [Description("Token returned by gh_plan")] string token,
        CancellationToken ct = default)
    {
        var result = await Writes.ConfirmAsync(token, ct);
        return Json(new { ok = result.Ok, exitCode = result.ExitCode, output = result.Output });
    }

    private static async Task<string> RunRead(string repoPath, GhReadRequest request, CancellationToken ct)
    {
        if (!Directory.Exists(repoPath))
        {
            return Json(new { ok = false, error = Strings.Format("DevLoopFolderMissing", repoPath) });
        }

        IReadOnlyList<string> args;
        try
        {
            args = GhCatalog.BuildRead(request);
        }
        catch (ArgumentException ex)
        {
            return Json(new { ok = false, error = ex.Message });
        }

        var result = await new ProcessGhRunner().RunAsync(repoPath, args, ct);
        return Json(new
        {
            ok = result.Ok,
            exitCode = result.ExitCode,
            output = result.Ok ? result.Stdout ?? result.Output : result.Output,
            note = Strings.Get("GhUntrustedNote"),
        });
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
