---
name: branch-cleanup
description: Clean up linked worktrees and local branches in McpBridge with one cleanup token. Use when the person asks to clean up worktrees, branches or submodules, or to remove finished work. Scan first, ask once, plan, then confirm.
---
# Branch and worktree cleanup

Tools: `cleanup_scan`, `cleanup_plan` (MCP), `git_confirm` (runs the token). Rules are in `src/Helpers/SourceControlHelper/SKILL.md`.

## Steps

1. Run `cleanup_scan` with the repo folder (base branch `wip`). Show one table: path, branch, state (dirty, top-level dirty, locked, prunable, detached, merged into wip, owner and whether it is active), and submodule state (dirty, unpushed, pointer mismatch, on worktree branch).
2. Ask the person once, with AskUserQuestion, which worktrees to clean up. Offer only worktrees the scan does not already refuse. Name the refused ones and why in the question text.
3. Run `cleanup_plan` with the chosen folders. Show the description and the refusals as returned. Do not add refusals of your own.
4. Ask for a yes. After it, run `git_confirm` with the token. Report each step's result, and any partial state on failure.
5. Remote branch deletes are a separate question. Only if the person asks, plan them with `git_plan` `delete_remote_branches` and confirm that token on its own.

## Rules

- Never remove a worktree owned by another active chat. Never touch the main checkout.
- Never push `main` or `dev`, never force-push, never delete a remote branch inside the cleanup token.
- Submodule work is published first (commit, merge into local `wip`, push `wip`, pointer on the parent's `wip`). A conflict stops before any push; a rejected push stops with partial state reported.
- A confirm that reports a changed snapshot is refused as a whole. Scan again and plan again; do not retry the same token.
- Use `git_plan` and `git_confirm` for every write. Raw git only where a tool errors, logged in the dogfood gaps table.
