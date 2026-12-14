# Branch and worktree unification

Branch: `feat/worktree-base-guard` (from `wip`). Repo: McpBridge. Done when every unit is green, merged to local `wip`, and the bridge serves it after a reinstall.

## Goal

The folder the chat opens on is the base. New work branches live as worktrees under a configured root (for example `F:\wt\`), so a branch `ournewbranch` is `F:\wt\ournewbranch`. The base branch and its folder are never deleted, switched or reset without a High approval. Submodules are initialised when a worktree is added and removed, after their changes are handled, when it is removed.

## Design rule: no gap between the two sides

One policy, consulted by every `git_plan` action that names a branch or a folder. The calling AI can reach the same change through `create_branch`, `switch`, `worktree_add`, `worktree_remove`, `delete_branch`, `delete_remote_branches`, `reset` or a push; each of them asks the same policy, so no route skips a check another route has. A test per action pins this.

Known gap today: `create_branch` checks the repo's branch-name pattern, `worktree_add` does not (`RuleGuard.Check` has no `worktree_add` case, and the new fail-closed default allows any action on `WriteActions`).

## Decisions (user, in chat)

- Worktree root: a machine setting plus an optional `worktreeRoot` in `repo-rules.json`; the repo wins.
- Base = the repo's main worktree (the first entry of `git worktree list --porcelain`), not the session folder.
- High approval for: deleting the base branch, removing or moving the base folder, switching the base folder to another branch, resetting or force-pushing the base branch.
- Removing a worktree with dirty or unpushed submodules: offer a commit and push sequence (one token), then deinit and remove.

## Units

1. **Worktree root and path.** `RepoRules.WorktreeRoot` (read from `repo-rules.json`), a machine setting with the same meaning, and `WorktreePath(repo, branch)`: repo value wins, else machine value; the branch name becomes one folder name (`feat/x` is `feat-x`); an invalid or traversal name is refused. Find the existing machine settings store first (the settings-store unit) and reuse it; add no new store. `worktree_add` with no `path` uses the computed path; an explicit `path` outside the root is refused. Done-state: root `F:\wt`, branch `feat/x` plans `git worktree add -b feat/x F:\wt\feat-x`; a path outside the root is refused; the repo value beats the machine value.
2. **Base identity and one policy.** `BasePolicy` with `BaseFolder(repo)` and `BaseBranch(repo)` read from the main worktree, and `Check(action, repo, branch, path)` that returns Allow, High or Refuse. Every action named above calls it from `PlanAsync`, `PlanSequenceAsync`, `PlanRemoteDeletesAsync` and `PlanSubmodulePushAsync`, and again at confirm (the branch or base can change between plan and confirm). A test per action proves the call, including a sequence step. Done-state: the table in "Policy" below holds, per action.
3. **Branch rules on both sides.** `worktree_add` applies the repo's branch-name pattern and protected-branch rules exactly as `create_branch` does (a shared check, not a copy). Done-state: a name that `create_branch` refuses is refused by `worktree_add`, and the reverse.
4. **Submodules on add and remove.** Add already runs `submodule update --init --recursive` and remove already deinits clean submodules and refuses dirty ones. Add the sequence: `worktree_remove` of a worktree with dirty or unpushed submodules requires `message`, plans per submodule `stage`, `commit`, `push`, then the pointer commit, then the remove, under one token, and still refuses at confirm if a submodule moved. Without `message` it refuses and names the submodules. Done-state: a worktree with a dirty submodule is planned as one sequence and, at confirm, leaves no submodule folder and no unpushed commit; the same worktree without `message` is refused.
5. **High gate wiring.** `ConfirmNeedsHigh` and `IsDestructiveStep` ask at High for any step the policy marks High. Pin that `reset` and a forced push already ask at High (no change), and that the base-branch delete, a base switch and a base `create_branch` ask at High. Done-state: `git_confirm` for each is High; every other worktree and branch action stays Low.
6. **Instructions and docs.** `git_plan`'s description, `docs/ide-bridge.md`, `src/Common/src/Resources/mcp-tools.md`, the repo `CLAUDE.md` (new branches are worktrees under the configured root; the base folder is not switched) and the SourceControlHelper self test name the new rules and any new argument. The docs-match and self-test coverage tests stay green.

## Policy

| Action | Base folder or base branch | Elsewhere |
|---|---|---|
| `delete_branch`, `delete_remote_branches` naming the base branch | High | Low (remote delete stays High as today) |
| `worktree_remove` of the base folder | Refused (git cannot remove it) | Low, with the submodule steps above |
| `switch` in the base folder | High | Low |
| `create_branch` in the base folder | High (it switches the base folder); the default path is `worktree_add` | Low |
| `reset`, forced push on the base branch | High (as today) | High (as today) |
| `worktree_add` | New worktree under the root | Refused outside the root |

## Notes

- A new worktree of a registered repo is registered by the broker with no prompt (repo `CLAUDE.md`); a worktree under `F:\wt\` must still be a worktree of the registered repo. Approving its scripts (`scripthelper approve-all`) stays a separate step after the person's yes in chat.
- `worktree_add` branches from the repo's current HEAD today (dogfood gap: no base ref option). A `from` ref (branch the new worktree starts at, default the base branch) is part of unit 1.
- Out of scope: moving an existing worktree (`git worktree move`), and `worktree_prune`.

## Review findings folded in (Sonnet review, 2026-12-14) and later decisions

User decisions after the review:
- Machine default root lives in the existing settings store (`src/Helpers/ConfigHelper/src/Settings`, global `%ProgramData%\AiDevHelpers\config.json`), as a new text key `worktree.root` (global only). SourceControlHelper references only Common, so it takes an `IWorktreeRootSource` (default none); MCP Core wires it from `SettingsResolver`. Repo `worktreeRoot` in `repo-rules.json` wins.
- `worktree_remove` of a linked worktree is Low (change `IsDestructiveStep`); High only for the base. The base folder itself is refused by git and by `CheckWorktreeRemoveAsync`.

Changes to the units:
- Order: unit 3 first (one line: `RuleGuard` `case "create_branch" or "worktree_add"` for the name pattern, with a test), then 1, 2, 5, 4, 6.
- `BasePolicy` is its own step, run independent of `IRepoRulesSource` (a repo with no rules file still gets base protection). `RepoRules.IsEmpty`, Read/Write and every `new RepoRules(` in tests change with `WorktreeRoot`.
- Policy runs per step in `PlanSequenceAsync`, in `PlanRemoteDeletesAsync` (name the base branch), parses the `push` refspec (`:base`, `+x:base`), runs before `VsCodeRoute` at confirm, and re-runs at confirm (`HeadSensitive`-style plan snapshot). Inside a submodule push the base is the submodule's own main worktree.
- High comes from `PendingWrite.RequiresHigh` set at plan (`ConfirmNeedsHigh` is synchronous and cannot read git).
- gh: `gh pr merge --delete-branch` names the base branch High too. Raw terminal, script and shell routes are out of scope (stated in the docs).
- Unit 4 is only what is not built: a plan-time snapshot of submodule HEADs compared at confirm; pointer commits before `deinit` (a failed commit must not leave a half-deinited worktree); a remove sequence planner modelled on `PlanSubmodulePushAsync` (sequence steps carry no `path`). `CheckWorktreeRemoveAsync` also runs at confirm. Init-after-add, deinit-clean and dirty refusal already exist; do not rebuild them.
- `worktree_add` gets a `from` ref (default the base branch). Path check: full path plus trailing-separator compare (`F:\wt2` is not under `F:\wt`), case-insensitive, no junction escape, root not inside the base folder; `feat/x` and `feat-x` folding to one folder is refused. A bare repo's first `worktree list` entry is the bare dir: handle `bare`.
- Extra tests: sequence step per base-changing action, VS Code route base switch, `reset` and `:base` refspec, no rules file, base moved between plan and confirm.

## Status (2026-12-14)

- Unit 3 done (`RuleGuard` applies the name rule to `worktree_add`).
- Unit 1 done: `RepoRules.WorktreeRoot`, the `worktree.root` settings key, `WorktreePaths`, `worktree_add` folder rules, MCP Core wiring, and the optional `from` start ref on `git_plan`. Deviation: with no `from`, the new branch starts at the HEAD of the folder it is planned from, not at the base branch as line 61 says. Changing the default to the base branch is a behaviour change; not done here, needs your yes.
- Unit 2 done: `BasePolicy` (own step, no rules file needed), `PendingWrite.RequiresHigh`, plan and confirm checks for single writes and sequence steps, `worktree_remove` of a linked worktree is Low. Delete, `reset`, forced push and `:ref` push were already High; pinned by tests. gh has no `--delete-branch` path, so no gh change was needed. Raw terminal, script and shell routes are outside the check.
- Unit 4 partly done: pointer commits now run before the submodule deinit, a moved submodule since the plan refuses the remove, and a dirty submodule refusal names the next call. The one-token remove is built too: `PlanWorktreeRemoveAsync` (`git_plan` `worktree_remove` with a `message`) stages and commits each dirty submodule, pushes each submodule's branch deepest first, then removes. A detached submodule is refused; a nested submodule whose parent changes only because of it needs a second pass.
- Unit 5 is covered by unit 2 (`RequiresHigh` feeds `IsDestructiveStep`).
- Unit 6 done: `docs/ide-bridge.md`, `CLAUDE.md`, `SelfTest.md`. `mcp-tools.md` has no `git_plan` row to change.

## Review gate

Sonnet review done 2026-12-14 (findings above). Re-run it if a unit changes `PendingWrite`, `ConfirmAsync` or `RuleGuard` again.
