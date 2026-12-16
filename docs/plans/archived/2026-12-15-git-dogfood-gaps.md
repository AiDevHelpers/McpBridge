# Git dogfood gaps: implementation plan

Source: `C:\Users\rsper\.claude\docs\dogfood.md` rows about git tools (2026-11-26 to 2026-12-15).
Base: `wip`. Branch: `plan/git-dogfood-gaps`. Worktree: `F:\source\McpBridge-wt\git-dogfood-gaps`.
Reviewed by a read-only Sonnet agent on 2026-12-15; its findings are folded in below.

Rules for every unit: TDD (failing test first, record the red run), lint before commit, commit via `git_plan` then `git_confirm` (or a commit file with `-F`), push the unit branch, merge finished work into local `wip` with no push. Units touching `BuildPending` or the two tool signatures run one at a time.

## Decided

- Token scoping (Unit 9): a planned token works only for the session that planned it. Another session, or a retry after a server restart, is refused and must plan again. Decided by the user on 2026-12-15.

## Already in wip (no unit)

- Per-step `mergeRef` in sequences (`PlanSequenceAsync`, SourceControlService.cs:336-368; tools SourceControlTools.cs:178, 283).
- `delete_remote_branches` with `branches` and `mergedInto` (`PlanRemoteDeletesAsync`, SourceControlService.cs:389; SourceControlTools.cs:176-177, 205-209).
- `reset`, `from` on `worktree_add`, and the base-branch default for `from`.

The dogfood rows for these may come from a stale server. Unit 0 settles that.

## Unit 0: server serves the current build

- Find which assembly the running tool schema comes from, and confirm it matches the `wip` source (`from` on `worktree_add`, `mergeRef`, `delete_remote_branches`).
- Done when a `worktree_add` plan with `from: wip` shows `wip` in its command, and a `delete_remote_branches` plan lists its branches. Record the check in the dogfood log.

## Unit 1: one server build, one tool set

- `server_control_status` reports the running build's version, start time and tool names. Its state file was stale (last updated 2026-11-30), so the report must come from the live process.
- Test: the status reports the version of the running build. Move this unit before the others that depend on the status.

## Unit 2: `delete_branch` force, if wanted

- Decide first whether an unmerged force is wanted at all. `delete_branch` already becomes `-D` when `mergedInto` is given (SourceControlService.cs:1176), and refuses unless the branch is an ancestor.
- If yes: add a `force` flag that is High-only, and skip only the ancestor check for it. Re-check at confirm (`ConfirmAsync`, line 871). Update the VS Code mapping (line 1035). Add `Strings` keys.
- Test: an unmerged branch is refused without `force`, and deleted only with it, at High.

## Unit 3: push with an explicit branch or pushRef

- The gap is narrower than the dogfood row: `RequireAPushableBranchAsync` (lines 719-732) already refuses ahead-0 pushes, but only when `branch` is empty and `pushRef` is null (line 193).
- Change: run the ahead-0 check for explicit `branch` and `pushRef` too. Decide refuse or warn; the code refuses today.
- Test: a push of an explicit branch with nothing new is refused with the existing `PushNothingNew` text.

## Unit 4: `create_branch` shows its base

- `create_branch` plans `switch -c <branch>` with no start ref (line 1172), and `from` is refused for any action but `worktree_add` (lines 173-176).
- Change: show "from HEAD (<branch>)" in the plan text. Do not relax `from`. This also covers the `create_branch` command that Unit 8b touches, so run them in order.
- Test: the plan command and text for `create_branch` name the base.

## Unit 5: git's error text in the tool result

- `git_plan` catches only `ArgumentException` (SourceControlTools.cs:227). `ConfirmGit` already returns git's output (lines 257-262).
- Find where "An error occurred invoking" is raised. Likely an uncaught exception in the tool layer. Add a catch for `InvalidOperationException` in the plan and confirm paths.
- Test: a forced git failure in `PlanGit` returns git's message in the result.

## Unit 6: `fetch` action

- `fetch` is not in `WriteActions` (line 77) or `BuildPending`. Add it: action list, tool descriptions in `git_plan` and `plan`, the VS Code mapping (line 1030). `LongCommands` already has `fetch`.
- Test: `fetch` plans `git fetch origin <branch>` with the long timeout.

## Unit 7: detached `worktree_add`

- `worktree_add` requires a branch (`WorktreeAddNeedsBranch`, line 1178), and both the folder (`ResolveWorktreeAddPath`, lines 240-251; `WorktreePaths.Folder`) and the base default (`from ??=`, line 208) assume one.
- Change: with `detach`, require `from` and a folder name (`path` or a new `name`). Skip the base-branch default for `detach`.
- Test: `detach` plans `git worktree add --detach <path> <from>`.

## Unit 8a: `--no-track` on `worktree_add`

- `worktree add -b X path origin/wip` auto-tracks `origin/wip`. Add `--no-track` at line 1180 (`BuildArguments`). `switch -c` from HEAD does not track, so only `worktree_add` changes.
- Test: `worktree_add` from `origin/wip` plans `--no-track`, and the new branch has no upstream after create.

## Unit 8b: `create_branch` base in the command

- Unit 4 covers the text. This unit covers the command, if a real start ref is wanted later. Skip it unless Unit 4's text is not enough.

## Unit 9: token scoping (waits for the open question)

- Tokens live in the in-memory `_pending` and `_sequences` (SourceControlService.cs:73, 764). There is no session concept.
- Define a session id source, and bind each token to it at plan time. Confirm refuses a token from another session.
- Tokens stay in memory: a restart loses them and the caller plans again. Report that loss as a refusal, not a bad token.
- Test: the rule chosen, with a red test first.

## Unit 10: live check and archive

- After a reinstall, run once on a scratch branch: `fetch`, `detach`, `--no-track`, the `from` default, and the `delete_remote_branches` batch.
- Record the results in the dogfood log, then move this plan to `docs/plans/archived/`.

## Not in this plan

- The `git_plan` timeout (partly fixed on `feat/git-write-guard`).
- The ECONNREFUSED outages, which need a server-side look first.
