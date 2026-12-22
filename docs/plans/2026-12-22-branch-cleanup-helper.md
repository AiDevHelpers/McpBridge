# Branch and worktree cleanup helper
State: implementing
Change: User decided: the helper commits, pushes and updates submodule pointers. This overrides the earlier no-commit, no-push rule for submodule work.
Change: User decided: the submodule publish step pushes to wip, not to the work branch. Submodule work is merged into the submodule's local wip, pushed to origin wip, and the superproject pointer is committed on wip.
Change: Peer request for the person: add worktree ownership (cleanup never removes a worktree whose owning chat is active) and one open worktree per chat (worktree_add asks in chat before a second one). Plan adds units 9 and 10; earlier units kept.
Branch: chore/cleanup-helper
Worktree: F:\source\McpBridge-wt\cleanup-helper

## Units

### Unit 1: Scan tool (read-only)
Status: pending

Read-only scan of superproject and nested submodules, deepest first. Done in commit f1434105 (worktree state, merge state, locked, detached, submodule depth order).

### Unit 2: Submodule publish step (merge to wip, push wip, pointer on wip)
Status: pending

Publish chain planner and runner done (538be725, 6b38b8be). Pointer placement decided: commit the pointer on the parent's work branch, then merge that into wip. Chain executor wiring is still to do.

### Unit 3: Cleanup plan tool with one token
Status: pending

Planner done (6b38b8be). PlanCleanupAsync wired for removals and deletes (b50aa3e0). Publish steps are refused for now.

### Unit 4: Confirm revalidation
Status: pending

At confirm, re-run the scan for every item and compare to its snapshot; refuse the whole token on any difference. Local deletes re-check ancestry against the local branch (partly done in b50aa3e0). Tests first: branch advanced after plan is refused; worktree gained a dirty file after plan is refused; failed middle step reports partial state.

### Unit 5: Keep remote branch deletes separate
Status: pending

Remote branch deletes keep PlanRemoteDeletesAsync and its own High approval. The cleanup token never deletes remote branches.

### Unit 6: Register tool and docs
Status: pending

Register the scan and plan tools in SourceControlTools.cs, list them in mcp-tools.md and ide-bridge.md (DocsMatchCodeTests must pass), and update SKILL.md with the cleanup and publish rules.

### Unit 7: Cleanup skill
Status: pending

Skill that runs the scan, shows worktrees, branches, submodules and owners, asks once, then plans and confirms one cleanup token.

### Unit 8: Lite gate, commit, merge
Status: pending

Run the lite gate in the worktree, commit, push chore/cleanup-helper, merge into local wip without pushing wip.

### Unit 9: Worktree ownership
Status: pending

worktree_add records the MCP session id of the chat that opened each worktree (the same SessionId the IDE lock uses, see commit dcbff8b9). The scan shows the owner per worktree. The cleanup plan refuses a worktree, or its branch, whose owning session is still running, however long it has been idle; liveness is the owning MCP session or process still being alive. Confirm re-checks ownership and refuses if the owner became active after planning. Tests first: owned-by-live-session refused; owned-by-ended-session allowed; owner shown in scan; ownership re-checked at confirm.

### Unit 10: One open worktree per chat
Status: pending

When a chat already owns an open worktree and asks worktree_add for another, do not create it. Reply naming the existing worktree and telling the chat to ask the person in chat. Only after the person says yes does the chat retry with an explicit approval argument, and then the worktree is created. Tests first: second worktree_add without approval creates nothing and names the existing worktree; with approval it creates; a chat with no open worktree is not blocked.
