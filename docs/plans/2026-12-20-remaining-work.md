# Remaining work after the 2026-12-19 session
State: draft

## Units

### Unit 1: Decide the unapproved wip pushes on origin
Status: pending

origin/wip has commits from the unit 1 session that the user did not approve: 2b74e740, c7eab19e and later merges up to the format fix. Decide with the user whether to keep them. A remote revert needs a non-force commit, not a force-push. Done when the user has decided and the decision is recorded here.

### Unit 2: Decide the git-submodule-helper merge on origin
Status: pending

Merge 15313685 (feat/git-submodule-helper into wip) is on origin. Keep it, or revert with a new commit. Done when decided and recorded.

### Unit 3: Bridge caller id: publish the AgentHelpers package and bump MCP Core
Status: pending

Needs the user's own yes to publish. Then bump MCP Core to the version containing ClaudeSessionInfo so title and branch stop being null in production. Done when the bump is merged into local wip and the MCP Core suite passes.

### Unit 4: Bridge caller id: merge units 3 to 5 and verify unit 6
Status: pending

Branch claude/bridge-caller-id-u3-6-17881e (4ee0dbb0, 29ba8e85, 7d6907f9) is not in wip; its plan copy conflicted and the wip version is reconciled. Build unit 5 in VS (BridgeHost.cs, BridgePackage.cs), then run unit 6 with two chats. Unit 6 install needs the user's yes typed in session bcid-units3-6. Done when the branch is merged into local wip and unit 6 is recorded in the plan.

### Unit 5: Format fix: propagate to the AgentHelpers submodule wip
Status: pending

Branch fix/format-gate (superproject 4cc28a48 in wip) points at AgentHelpers 52c99d5, which is on origin only. Merge fix/format-gate into the submodule's local wip, then push only if the user asks. Done when the submodule's wip contains 52c99d5.

### Unit 6: Full gate: finish the steps not yet run
Status: pending

The format and build steps pass. Still to run: the test step (dotnet test with the Tpm filter excluded), gate-tpm.ps1 (needs someone at the machine for UAC), and the VS Code npm steps. Done when every line of the full gate passes or each failure is recorded with its cause.

### Unit 7: Git submodule helper: gh workflow confirm test
Status: pending

Units 4 to 6 are verified at helper level. Missing: a token-level test that a gh workflow run with a tag input asks for High confirmation through git_confirm. Done when that test exists and is green.

### Unit 8: Installer: stop the leftover Setup and remove the installer-build worktree
Status: pending

Setup PID 15792 and its child 1556 still run from F:\source\McpBridge-wt\installer-build and lock the setup exe. Close them with the user's yes, then remove the worktree (submodules: git worktree remove --force after VS is closed). Done when the folder is gone.

### Unit 9: MCP Http respawn and stale worktrees
Status: pending

AiDevHelpers.Host (PID 47992) respawns AiDevHelpers.MCP.Http after it is closed. Decide with the user whether to stop the host. Stale worktrees left: bridge-caller-id-u3-6-17881e (unmerged work; keep until unit 3 to 5 are merged), debug-install, planning, submodule-pointers, and the feat/settings-repo-dropdown worktree (dirty). Remove only the clean, merged ones after the user's yes. Done when the list matches what the user wants kept.

### Unit 10: Log dogfood gaps for remaining tool issues
Status: pending

The gaps logged on 2026-12-19 are in C:\Users\rsper\.claude\docs\dogfood.md. Check any later failure is added there. Done when the gaps table covers every tool issue hit in the work above.
