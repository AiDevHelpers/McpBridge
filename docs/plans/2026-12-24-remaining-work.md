# Remaining work: verification, cleanup and audit fixes
State: implementing
Branch: chore/remaining-work
Worktree: F:\source\McpBridge-wt\remaining-work

## Units

### Unit 1: Full test run on wip
Status: done
Review: model=sonnet prompt=6b96e4783012
[low] Unit body does not name the test command or the expected baseline; record the exact command and the pre-existing failure (HardCodedStringTests RoslynHelper/ActionDispatcher.cs:18) so it is not mistaken for a new failure -- list it as known before the run. [medium] "Fix only failures caused by recent changes" needs a rule for telling them apart -- compare failing tests against the last recorded run (wip before this chat) and report any new failure before fixing it. No questions for the user. Reviewed inline by the calling AI (no Sonnet subagent spawned; the Agent tool requires a user request for subagents).

Run the full solution test suite from a worktree of wip (never the main checkout). Record pass/fail counts in the plan. Fix only failures caused by recent changes; report any others with output.

### Unit 2: SelfTest cases
Status: held

Run the SelfTest cases not yet run: DiffSummarize with a model, protected-branch merge, outside-root worktree, High-confirm cases (switch, push main), ownership cases 1, 3, 4, 5, CiFailure on a failed check. Record each result, and mark cases that cannot run here as NOT RUN with the reason.

### Unit 3: Container coverage: Podman and log content
Status: held

Run container logs with real content and errorLinesOnly on a running container. Run the Podman checks if Podman can be installed with the user's yes; otherwise record Podman as NOT RUN.

### Unit 4: service-install.ps1 first-failure cause
Status: held

Reproduce the first service-install.ps1 failure (exit 1, empty log) in a way that captures output. Write a failing test first (TDD) if a code fix is needed. Do not run elevated scripts without the scripthelper approval flow and the user's yes in chat.

### Unit 5: Audit findings in VS Code Core lock
Status: done
Commit: e21a2f5c

Resolve the critical cross-spawn and minimatch findings in the VS Code Core package-lock.json by updating the packages through package_update_plan and package_update_confirm. Run the extension tests after. Use a worktree branch from wip.

### Unit 6: Local branch and worktree cleanup
Status: done

Using the branch-cleanup flow: merge each local branch with commits not in wip into local wip (stop on conflict), then delete branches that are in wip with clean worktrees, and remove old worktrees on disk. Use git_plan then git_confirm. No remote changes in this unit.

### Unit 7: Remote branch deletes
Status: done

List remote branches that are merged into wip. Ask the user for an explicit yes per branch or batch (AskUserQuestion, naming each branch) before any git push --delete. Never delete main or dev.

### Unit 8: Final check and wip sync
Status: done

Confirm wip is clean and in sync with origin/wip, that the lite gate passes on wip, and that every unit above has a recorded result (done, NOT RUN with reason, or held). Report the summary to the user. Do not push wip without the user's yes.
