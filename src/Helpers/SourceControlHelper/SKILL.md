---
name: source-control-rules
description: Git writes go through git_plan then git_confirm; submodule worktrees need Visual Studio closed before removal; never push wip, main or dev without the person's yes.
---
# Source control rules

- Git writes go through `git_plan`, then `git_confirm`. `git_status` and `git_diff` run directly.
- Work in a worktree from the base branch (`worktree_add`). Do not change the main checkout's branch.
- Push only your own work branch (`git push -u origin <branch>`). Never push `wip`, `main` or `dev` unless the person says so; never force-push.
- `worktree_remove` refuses a worktree that contains submodules. Close Visual Studio on it, then `git worktree remove --force <path>`, and delete any folder left behind.
- Raw `git` only where the tool errors; log that in the dogfood gaps table.
