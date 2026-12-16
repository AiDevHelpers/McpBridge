# Git submodule helper

Branch: `feat/git-submodule-helper` (from `wip`). Repo: McpBridge. Done when every unit below is green, merged to local `wip`, and the bridge serves the new actions after a reinstall.

## Units

1. **Status (done, commit 32a209dc).** `SourceControlService.SubmoduleStatusAsync`: per submodule, Path, Commit, Branch, Dirty, Unpushed. Each check runs inside the submodule folder. Uninitialized (`-`) entries are listed with no checks. Paths with spaces parse.
2. **Push check (done, commit 32a209dc).** `RequireCleanTreeAsync` passes `--ignore-submodules=untracked` for push. A modified tracked file or moved commit pointer still refuses the push.
3. **Submodule push sequence.** No `pointer_commit` action: the pointer is `[stage <submodule path>, commit]` in the superproject, which sequences already support. Add a per-step `RepoPath` to `PendingWrite` so the submodule push runs in the submodule folder and the pointer step in the superproject. Add a per-step state check: each `PendingWrite` stores its own `PlannedState`, checked just before that step runs (not once for step 0), and `submodule_push` joins `HeadSensitive`. Add a `RulesPath` (the superproject) to `PendingWrite`, separate from `RepoPath`: the rule lookup and `CurrentBranchAsync` use `RulesPath`, because `FileRepoRulesSource.For` on a submodule folder finds the submodule's rules, not the superproject's. Make `RuleGuard.Check` fail closed: an action with no case is refused, not allowed, and add `submodule_push` to `NeedsCurrentBranch`. Before the ancestor check, `fetch` in the submodule; compare the branch name fixed at plan time, not a re-read HEAD; a git error reads as a named "could not verify" refusal, not "unpushed". The unpushed check is the commit itself: `merge-base --is-ancestor <pointer> origin/<branch>` after a fetch. Handle detached HEAD, a missing upstream, and an uninitialized submodule (`-`) explicitly, and refuse each with a named reason. Add one confirm-time hook for this check in `ConfirmAsync`. Refuse `submodule_push` to a protected branch: add a `RuleGuard` case, and test that a new action with no rule case is refused, as `CheckGh` does. Done-state: a sequence with one submodule push and one pointer commit runs in order; a moved or unpushed submodule is refused at confirm before any step runs.
4. **Tags.** First, a shared `ls-remote --tags origin` helper (peeled `^{}` for annotated tags). A network or auth failure is reported as unknown, never as missing. Then `git_plan` action `tag` (annotated `vX.Y.Z` at a validated rev, with a strict regex, not `RefName.IsValid`) and `push_tag` (explicit `refs/tags/<name>` refspec, no force, no `+`). Add `push_tag` to `IsDestructiveStep` by action name (`Action == "push_tag"`), not by its arguments, so `git_confirm` asks at High; test `ConfirmNeedsHigh`. Done-state: a tag that exists locally or on origin is refused at plan time; a moved tag is refused; `push_tag` gates at High.
5. **Release check.** Read action `release_ready` using the unit 4 helper. Defined terms: "tag on origin" = peeled tag present in `ls-remote`; "commit on origin" = the tag's commit is an ancestor of some `origin/*` branch after a fetch. The workflow checks out `inputs.tag`, so the check names that ref and nothing else. Done-state: release refuses when the tag is missing on origin, and reports unknown on a network failure.
6. **Workflow inputs.** Through `git_plan` with `tool: gh` (the real entry, not a separate `gh_plan`). Add `Inputs` (a dictionary) to `GhWriteRequest`; emit one `--raw-field key=value` per pair. Validate the key with `^[A-Za-z0-9_-]+$`, refuse an empty value and control characters. Include inputs in the description and in `RuleTarget`. A workflow run whose inputs include `tag` is High: `git_confirm` asks the person before it runs, and the gate test covers it. Done-state: the planned command shows every input, a bad key is refused, and a tag input gates at High.

Units 3–6 are not started. Units 1–2 are done and green (helper suite, MCP Core suite, lint).

## Dogfood gaps (from dogfood.md, git rows)

Mapped to a unit where the git helper change touches the code; otherwise listed as separate work.

- **Sequence `branch` reused for every step** (merge into wip). Add a per-step or `mergeRef` argument. Unit 3.
- **Branch changed by another process** (commit landed on the wrong branch). Extend the per-step state check to the branch name. Unit 3.
- **Push with nothing new** ("Everything up-to-date"). `plan` reports "ahead 0" before asking. Unit 3.
- **Detached HEAD push** needs a branch name. `plan` says "pick a base" up front. Unit 3.
- **Worktree add with a detached ref** (`branch: origin/wip` makes a branch named `origin/wip`). Needs a `detach` or `ref` option. Separate change in `worktree_add`.
- **Server down or connect timeout** drops the git tools. The shim should return a retryable error. Separate.
- **`file_edit` refused without `reason`.** Default `reason` to the edit description. Separate.
- **Tray refusals with no prompt shown** (`run_tests`, `terminal_session`). Separate.
- **Built but not running:** `reset`, `delete_remote_branches`, merge, worktree actions and the approval command text are in `wip`. Need a rebuild and reinstall. Covered by the reinstall step.

## Review gate

Sonnet read-only review (first pass): applied. Findings folded into units 3–6: approval hole for `push_tag`, RuleGuard cases, per-step repo path, dropped `pointer_commit`, exact-commit unpushed check, unit ordering, strict tag validation, real gh entry. Decided by the user: a workflow run whose inputs include a tag is High. A re-review is due before unit 3 because unit 3 changes `PendingWrite` and `ConfirmAsync`.

## Notes

- The wip push is blocked until a reinstall loads unit 2. The installed service still runs the old push check.
- Repo rule: `wip` is pushed only when the user explicitly names it. The new push paths (`submodule_push`, `push_tag`) refuse a `wip` target unless the request names it, and `RefusalAsync` at confirm covers them too.
- VS Code route: the new actions stay on git.exe (no route), so the route question does not arise for them.
- Tag and release gaps are listed in units 4–6; they are what the v1.0.20 release needs.
