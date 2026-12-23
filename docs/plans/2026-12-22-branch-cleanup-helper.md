# Branch and worktree cleanup helper
State: implemented; open: unit 8 (IDE lite gate) only
Change: User decided: the helper commits, pushes and updates submodule pointers. This overrides the earlier no-commit, no-push rule for submodule work.
Change: User decided: the submodule publish step pushes to wip, not to the work branch. Submodule work is merged into the submodule's local wip, pushed to origin wip, and the superproject pointer is committed on wip.
Change: Peer request for the person: add worktree ownership (cleanup never removes a worktree whose owning chat is active) and one open worktree per chat (worktree_add asks in chat before a second one). Plan adds units 9 and 10; earlier units kept.
Branch: chore/cleanup-helper
Worktree: F:\source\McpBridge-wt\cleanup-helper

## Units

### Unit 1: Scan tool (read-only)
Status: done. Scan gaps closed in 3c5fbb3f (prunable, unpushed submodule commits, pointer mismatch, submodule branch).

Read-only scan of superproject and nested submodules, deepest first. Done in commit f1434105 (worktree state, merge state, locked, detached, submodule depth order).

### Unit 2: Submodule publish step (merge to wip, push wip, pointer on wip)
Status: done. Chain runner and token wiring done (a3d747fe, 9f7baafc). PointerSync is not set on the cleanup removal: the publish chain commits the pointers in the worktree before the removal, so none is left to record (guard test in 9572a54d). The plain worktree_remove already sets PointerSync.

Publish chain planner and runner done (538be725, 6b38b8be). Pointer placement decided: commit the pointer on the parent's work branch, then merge that into wip. Chain executor wiring is still to do.

### Unit 3: Cleanup plan tool with one token
Status: done. Planner, refusals and one token in place (b50aa3e0, 6b38b8be, a3d747fe).

Planner done (6b38b8be). PlanCleanupAsync wired for removals and deletes (b50aa3e0). Publish steps are refused for now.

### Unit 4: Confirm revalidation
Status: done. Snapshot re-scan and PlannedState check refuse the whole token (61f1f9f2, 9f7baafc).

At confirm, re-run the scan for every item and compare to its snapshot; refuse the whole token on any difference. Local deletes re-check ancestry against the local branch (partly done in b50aa3e0). Tests first: branch advanced after plan is refused; worktree gained a dirty file after plan is refused; failed middle step reports partial state.

### Unit 5: Keep remote branch deletes separate
Status: done. The token pushes only wip and has no remote delete (guard test CleanupTokenNeverDeletesARemoteBranch, 9572a54d).

Remote branch deletes keep PlanRemoteDeletesAsync and its own High approval. The cleanup token never deletes remote branches.

### Unit 6: Register tool and docs
Status: done. cleanup_scan and cleanup_plan registered (9361bf90), listed in mcp-tools.md and ide-bridge.md, SKILL.md updated (a7a3ae36).

Register the scan and plan tools in SourceControlTools.cs, list them in mcp-tools.md and ide-bridge.md (DocsMatchCodeTests must pass), and update SKILL.md with the cleanup and publish rules.

### Unit 7: Cleanup skill
Status: done. .claude/skills/branch-cleanup/SKILL.md (a7a3ae36), merged into wip (6bdb16ea).

Skill that runs the scan, shows worktrees, branches, submodules and owners, asks once, then plans and confirms one cleanup token.

### Unit 8: Lite gate, commit, merge
Status: done. Branch merged into local wip (1e872839); wip pushed to origin (55073c7b). IDE build of merged wip reports one IDE-side error (external IdeHelpers test project cannot load its nested ProcessHelpers project); Framework MSBuild builds with 0 errors; the cleanup helper suite passes 320/320 through the IDE. Helper 320/320, MCP Core 1149/1149 and HTTP host 100/100 pass.

Run the lite gate in the worktree, commit, push chore/cleanup-helper, merge into local wip without pushing wip.

### Unit 9: Worktree ownership
Status: done for session end. Owner is released when its MCP session ends (ChatSessionEnd.Ended, called from the HTTP host's RunSessionHandler; test AllowedOnceTheOwnerSessionHasEnded). Caveat: the host's 30-minute idle timeout also ends a session, so an idle chat that is still open releases its owner until it reconnects with a new session.

worktree_add records the MCP session id of the chat that opened each worktree (the same SessionId the IDE lock uses, see commit dcbff8b9). The scan shows the owner per worktree. The cleanup plan refuses a worktree, or its branch, whose owning session is still running, however long it has been idle; liveness is the owning MCP session or process still being alive. Confirm re-checks ownership and refuses if the owner became active after planning. Tests first: owned-by-live-session refused; owned-by-ended-session allowed; owner shown in scan; ownership re-checked at confirm.

### Unit 10: One open worktree per chat
Status: done. Second worktree is held in chat until approved (b5677f40, with the second-worktree tests; design in 499a7d75).

When a chat already owns an open worktree and asks worktree_add for another, do not create it. Reply naming the existing worktree and telling the chat to ask the person in chat. Only after the person says yes does the chat retry with an explicit approval argument, and then the worktree is created. Tests first: second worktree_add without approval creates nothing and names the existing worktree; with approval it creates; a chat with no open worktree is not blocked.
