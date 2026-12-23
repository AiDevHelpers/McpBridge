---
name: source-control-rules
description: Git writes go through git_plan then git_confirm; submodule worktrees need Visual Studio closed before removal; never push main or dev without the person's yes.
---
# Source control rules

- Git writes go through `git_plan`, then `git_confirm`. `git_status` and `git_diff` run directly.
- Work in a worktree from the base branch (`worktree_add`). Do not change the main checkout's branch.
- Push only your own work branch (`git push -u origin <branch>`). Never push `main` or `dev` unless the person says so; never force-push.
- `worktree_remove` refuses a worktree that contains submodules. Close Visual Studio on it, then `git worktree remove --force <path>`, and delete any folder left behind.
- Raw `git` only where the tool errors; log that in the dogfood gaps table.

## Branch and worktree cleanup

- `cleanup_scan` is read-only: worktrees, branches and submodules with dirty, unpushed, pointer-mismatch and owner state.
- `cleanup_plan` takes the worktree folders to remove and returns one token. Refused worktrees (main checkout, locked, detached, prunable, unmerged, unpushed submodule commits, owned by another active chat) are listed and left out. Nothing runs until `git_confirm`.
- Order inside the token: submodules deepest first, then each worktree, then its branch. Confirm re-scans every item and refuses the whole token if any snapshot changed.
- The cleanup token never deletes a remote branch. Remote deletes are a separate `git_plan` `delete_remote_branches` with its own approval.
- Submodule publish (inside the token, for submodules with work or unpushed commits): commit on the submodule's work branch, merge into its local `wip`, push `wip` to origin, then commit the pointer on the parent's `wip`. Never push `main` or `dev`; never force-push. The chain stops on a conflict before any push, and stops on a rejected push with the partial state reported.
- A worktree owned by another active chat is never removed. A chat may remove its own worktree.
