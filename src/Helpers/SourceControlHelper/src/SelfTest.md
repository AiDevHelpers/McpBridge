# SourceControlHelper self test

Tools: `GitStatus`, `GitDiff`, `GitReleaseReady`, `DiffSummarize`, `GitPlan`, `GitConfirm`, `CleanupScan`, `CleanupPlan`, `PrChecks`, `CiFailure`.

## Full self test

Fixture: a scratch git repo with one commit on `main` and one modified tracked file.

- `GitStatus` (repoPath = fixture): PASS when `ok` is true, `branch` is `main`, and `changes` lists the modified file with `worktree` `M`.
- `GitDiff` (repoPath = fixture, staged = false): PASS when `ok` is true and `output` contains the added line.
- `DiffSummarize` (repoPath = fixture, staged = false): PASS when `ok` is true, `files` lists the changed file, `added` is at least 1 and `summary` is null with a `note` (no model given).

- `GitPlan` (repoPath = fixture, action = stage, paths = the modified file): PASS when `ok` is true and `token` is returned. The file must still show unstaged in `GitStatus`.
- `GitConfirm` (token from the previous call): PASS when `ok` is true, and `GitStatus` now shows the file staged.
- `GitConfirm` (same token again): PASS when `ok` is false and `output` says the token is used or unknown.
- `GitPlan` (action = rebase_hard): PASS when `ok` is false and `error` names the unknown action.
- `GitPlan` (action = push, on a branch that is behind `origin`): PASS when `command` shows `git merge` of `origin/<branch>` before the push; after `GitConfirm` origin holds both sides. With a conflicting change, `GitConfirm` fails, no merge is left in progress and nothing is pushed.
- `GitPlan` (action = safe_switch, branch = another local branch, in a scratch worktree with a changed file and its solution open): PASS when `GitConfirm` closes the solution, commits the file, merges it into the main checkout's branch, switches, leaves the target containing that branch and reopens the solution in the same window.
- `GitPlan` (action = push, pushRef = a branch name): PASS when `ok` is true and `command` is `git push origin HEAD:refs/heads/<name>`.
- `GitPlan` (action = merge_abort, no merge in progress): PASS when `ok` is false and `error` says no merge is in progress.
- `GitPlan` (action = worktree_remove, path = the main worktree): PASS when `ok` is false and `error` says the main worktree cannot be removed.
- `GitPlan` (action = switch, branch = another branch, repoPath = the main worktree): PASS when `ok` is true; `git_confirm` for that token then asks at High. The same plan from a linked worktree stays Low.
- `GitPlan` (action = delete_branch, branch = a branch not merged into `main`, mergedInto = main): PASS when `ok` is false and `error` names the branch as not merged.
- `GitPlan` (action = merge, branch = a ref, on a repo where the rules protect the current branch): PASS when `ok` is false and `error` says merging into a protected branch is refused.

## Worktree, fetch and base-branch cases

Run these in the scratch repo after the full self test. Each plan goes through `GitPlan`, then `GitConfirm` where a step says so. Use a fixture with a `main` branch and an `origin` remote that has `main`.

- `GitPlan` (action = worktree_add, path = a new folder, from = a ref, no branch): PASS when `ok` is true and `command` contains `worktree add --detach`. After `GitConfirm`, the folder exists, its `HEAD` is the ref, and `git -C <folder> submodule status` lists no line starting with `-`.
- `GitPlan` (action = worktree_add, branch = a new name, path = a new folder, from = a ref): PASS when `ok` is true and `command` contains `worktree add --no-track -b <branch>` and ends with the ref. After `GitConfirm`, `git -C <folder> rev-parse --abbrev-ref @{u}` fails (no upstream), and `git -C <folder> submodule status` shows no line starting with `-`.
- `GitPlan` (action = worktree_add, branch = a new name, path = a new folder, no from): PASS when `ok` is true and `command` ends with the planning folder's branch (not `HEAD`).
- `GitPlan` (action = worktree_add, no path): PASS when `ok` is false and `error` names the missing folder.
- `GitPlan` (action = worktree_add, no branch, no from): PASS when `ok` is false and `error` names `from`.
- `GitPlan` (action = worktree_add, path outside the worktree root): PASS when `ok` is false and `error` says the folder is outside the root.
- `GitPlan` (action = worktree_remove, path = a worktree from the case above): PASS when `ok` is true; after `GitConfirm` the folder is gone and `git worktree list` no longer lists it.
- `GitPlan` (action = create_branch, branch = a new name): PASS when `command` says `from HEAD (<current branch>)`.
- `GitPlan` (action = fetch, no branch): PASS when `ok` is false and `error` says fetch needs a branch name.
- `GitPlan` (action = fetch, branch = main): PASS when `ok` is true and `command` is `git fetch origin main`.
- `GitPlan` (action = push, branch = main, no pushRef): PASS when `ok` is true and `git_confirm` for that token asks at High.
- `GitPlan` (action = push, branch = a branch with no new commits): PASS when `ok` is false and `error` says there is nothing new to push.

Record each as PASS or FAIL with the exact arguments and reply. Use a scratch repo only.

## Worktree ownership and the second-worktree hold

Run these in the scratch repo with `origin` and `main`, from one chat (one MCP session). A plan that holds returns no token; a plan that goes ahead returns one.

- `GitPlan` (action = worktree_add, branch = `feat/one`, path = a new folder, from = `main`): PASS when `ok` is true and a token is returned. After `GitConfirm`, the folder exists.
- `GitPlan` (action = worktree_add, branch = `feat/two`, path = another new folder, from = `main`, no approval): PASS when `ok` is false, `needs_chat_approval` is true, `existing_worktree` is the first folder's full path, `error` says to ask the person in chat, and no token is returned. The second folder must not exist.
- `GitPlan` (same as above, `secondWorktreeApproved` = true): PASS when `ok` is true and a token is returned. After `GitConfirm`, the second folder exists.
- `GitPlan` (action = worktree_add, same chat, after the first folder was removed by `GitPlan` worktree_remove and `GitConfirm`): PASS when `ok` is true with no approval, because the first worktree no longer exists.
- `GitPlan` (action = worktree_add, from a second chat with no open worktree, no approval): PASS when `ok` is true with a token.

Record each as PASS or FAIL with the exact arguments and reply. Run the second chat in a new MCP session, not the same one.

## PrChecks and CiFailure

These read GitHub through `gh`, so they need `gh` signed in and a repo with a pull request.

- `PrChecks` (repoPath = a repo with an open pull request, pr = its number): PASS when `ok` is true and `checks` lists each job with `name`, `state` and `bucket`.
- `PrChecks` (pr = a number that has no pull request): PASS when `ok` is false and `error` is not empty.
- `CiFailure` (same repo, a pull request whose checks all pass): PASS when `ok` is false and `error` says no check has failed.
- `CiFailure` (a pull request with a failed check): PASS when `ok` is true, `job` and `runId` are set, and `lines` holds the error lines of the log. NOT RUN when no such pull request exists.
