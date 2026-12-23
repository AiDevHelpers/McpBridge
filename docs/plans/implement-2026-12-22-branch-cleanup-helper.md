# Implement: Branch and worktree cleanup helper
Plan: docs/plans/2026-12-22-branch-cleanup-helper.md
Worktree: F:\source\McpBridge-wt\cleanup-helper
Branch: chore/cleanup-helper

## Unit 1: Scan tool (read-only)

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Add a read-only scan to SourceControlService and expose it as a tool. Walk the superproject and every nested submodule recursively, deepest first. For each linked worktree and local branch report: clean or dirty (superproject files, untracked files and stashes included), merged into wip, whether it contains submodules, locked, prunable, detached HEAD with commits not reachable from any branch, and for each submodule whether it has uncommitted work, unpushed commits to origin/wip, or a pointer that differs from the superproject's recorded commit. Tests first: dirty top-level file, dirty nested grandchild, unpushed submodule commit, locked worktree, detached HEAD. The plan tool and confirm revalidation call this same scan code.

## Unit 2: Submodule publish step (merge to wip, push wip, pointer on wip)

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

For each submodule with uncommitted work or unpushed commits, the cleanup token runs, deepest first: commit the work on the submodule's work branch, merge that branch into the submodule's local wip (no PR), push wip to origin with the push tool, then stage the submodule's new commit in its parent and commit the pointer on the parent's wip. Repeat up to the superproject. The helper pushes wip only because the person asked for it in this plan; it never pushes main or dev and never force-pushes. Refuse the token if the submodule has no remote, the merge conflicts, the push is rejected, or the parent's wip is not checked out in the main checkout. Tests first: commit then merge then push then pointer order; a rejected push stops the chain and reports partial state; a conflict stops the chain before any push.

## Unit 3: Cleanup plan tool with one token

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Add a plan action that takes a list of worktrees and local branches and returns one token for the local removals, deletes and submodule publish steps. Order: submodules deepest first, then each worktree, then its branch. Each step carries a snapshot: target tip SHA, worktree HEAD SHA, dirty=false after publish. Refuse at plan time: dirty worktrees not covered by the publish step (top-level files), unmerged branches, locked worktrees, a branch checked out in a worktree not on the list, wip or the base branch as a deletion target, the branch checked out in the main checkout. Tests first for each refusal and for ordering.

## Unit 4: Confirm revalidation

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

At confirm, re-run the scan for every item and compare to its snapshot; refuse the whole token on any difference. For local deletes in RunSequenceAsync, re-check ancestry against wip and pin the tip SHA so branch -D runs only when the tip is unchanged. Tests first: branch advanced after plan is refused; worktree gained a dirty file after plan is refused; a failed middle step leaves earlier merges, pushes and removals done and reports partial state clearly.

## Unit 5: Keep remote branch deletes separate

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Remote branch deletes keep PlanRemoteDeletesAsync and its own High approval. The cleanup token pushes wip only as in the publish step and never deletes remote branches. Test: the cleanup token contains no remote delete.

## Unit 6: Register tool and docs

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Register the scan and plan tools in src/MCP/Core/src/SourceControlTools.cs, list them in src/Common/src/Resources/mcp-tools.md and docs/ide-bridge.md (DocsMatchCodeTests must pass), and update src/Helpers/SourceControlHelper/SKILL.md with the cleanup and submodule publish rules.

## Unit 7: Cleanup skill
Status: done 2026-12-23. Skill in a7a3ae36, merged into wip 6bdb16ea. Lite gate passed without the IDE: changed files only docs, no affected tests, lint and project audit clean, build via Framework MSBuild.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Add a skill that runs the scan, shows a table of worktrees, branches and submodules with state, asks the person once, then plans one cleanup token and confirms it. Remote branch deletes are a separate question and token.

## Unit 8: Lite gate, commit, merge

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Run the lite gate (.claude/reference/lite-gate.md) in the worktree. Commit, push chore/cleanup-helper to origin, then merge into local wip without pushing wip.
