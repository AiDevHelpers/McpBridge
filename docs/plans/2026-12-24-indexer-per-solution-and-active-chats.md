# Indexer: one database per solution, and index only what active chats work in
State: done
Change: User, 2026-12-24: the Indexer page must list every solution immediately, with total files, indexed files and status.
Change: Sonnet review folded in; user decided: delete stale data, one row per solution, a chat idle 30 minutes is inactive, index everything when no active chat has a solution.
Branch: feat/indexer-per-solution
Worktree: F:\source\McpBridge-wt\indexer-deadlock

## Open (2026-12-24)

- All four units are merged and pushed to `wip`; last run 4983 passed, 0 failed, 1 skipped.
- Not installed or checked live: each unit's live "Done" condition. The first pass rebuilds every index.
- Not done: closing idle writers (unit 1), left out because of a race with shared writer users.

## Units

### Unit 1: One database per repository and solution
Status: done
Review: model=sonnet prompt=941974775920
[high] A pass must enumerate the index's own .db files to remove rows of gone solutions; delete the db when empty. [medium] Delete old per-root files with -wal, -shm, .bak-*; clear pools; tolerate IOException. [medium] Closing idle writers races with shared writer users. [medium] A git failure must not change a cached key; resolve submodules with --show-superproject-working-tree, nested too.

Decisions (user, 2026-12-24): one database per solution, matched by repo; a linked worktree shares the main worktree's database; a submodule is its own repo; stale data is deleted.

Key: main-equivalent full solution path. For a submodule solution use the superproject's main worktree plus the submodule-relative path, never the gitdir. Cache the solution-to-database mapping; a git failure must not silently change the key. Remove the roots parameter and update callers (IndexCoordinator, CodeIndexTools) and docs/ide-bridge.md.

Open cost: run migrations and ANALYZE once per path per process, open queries without them, close idle writers.

Cleanup: each pass deletes entries whose solution file is gone; the old per-root .db files are deleted once replaced.

Failing tests first: two solutions under one root differ; worktree equals main; submodule inside a linked worktree equals main's submodule; same file name in two repos differs; git failure; two worktrees sharing a file keep separate results; a removed solution's entries go. Replace the existing test that A.sln and B.slnx share a file.

Done: tests pass; a live pass writes one file per solution and the old file is gone.

### Unit 2: List every solution at once with total files, indexed files and status
Status: done
Review: model=sonnet prompt=f27c4348aa70
[high] Keep unknown-path re-index refused synchronously and update IndexerAdminTests for the queued run. [high] Keep Solutions as real paths; fold rows only in status, map back on re-index; show main's counts. [medium] A watcher-overflow reconcile must not reset known rows. [medium] CodeIndex needs a count method and a per-file progress callback. [medium] Decode new fields with TryGetProperty; default record parameters; keep version 1.

Decisions (user, 2026-12-24): a solution appears as soon as it is found, with total files, indexed files and status (queued, indexing, done, failed, waiting for a chat); one row per solution, worktrees folded in.

Scan all roots, worktrees and active chat folders first and publish every row as queued with the total unknown; count totals, then index. Status answers only from memory, never opening a database. A re-index request is queued and acknowledged at once. Catch failures per solution (a malformed .slnx included) and mark that row failed. New status fields decode as optional. Define precedence when two processes report one solution. Update grid rows in place.

Failing tests first: every solution listed before any finishes; status answers during a blocked pass and a re-index; bad .slnx then good one; old-format reply still decodes; rows show total, indexed and status.

Files: IndexCoordinator.cs, CodeIndex.cs, IndexerAdminWire.cs, IndexerAdmin.cs, IndexerViewModel.cs, the Indexer page, Tray Strings.resx.

Done: tests pass; live, the list is filled within seconds of a restart.

### Unit 3: Know which folders active chats work in
Status: done
Review: model=sonnet prompt=86c965deeee2
[high] Send and read X-AiDev-Folder on its own for activity; leave ChatRequest.FromHeaders unchanged. [medium] Idle expiry must raise the change event from a timer with TimeProvider; record activity in the CallTool filter. [medium] The interface returns raw folders; the coordinator resolves repositories.

Decisions (user, 2026-12-24): a chat's scope is its repository or worktree, submodules included; a chat with no tool call for 30 minutes is inactive until its next call.

Only the HTTP server hosts tools; the folder arrives per request in X-AiDev-Folder. The shim sends the folder even without a chat id and ends its session on exit. Never fall back to the server's own directory. Key by MCP session id. The interface (active folders plus a change event) lives in CodeIndexHelper.

Failing tests first: a session with a folder appears; ending or idling removes it; no header gives nothing; two chats on one folder, one ends; one chat with two sessions; a submodule folder resolves to its repository; the change event fires.

Files: CodeIndexHelper (interface), MCP/Core (service, registration), MCP/Shim, Tray/MCP.Http.

Done: tests pass.

### Unit 4: Index only what active chats work in
Status: done
Review: model=sonnet prompt=14b268c1a350
[high] Keep a per-solution dirty entry with its force set until that solution is indexed. [medium] Resume and the active-folder change must drain the queue. [medium] With no active source, behaviour is unchanged; with one, calls return when eligible solutions are done. [low] The new dependency is optional on the service and coordinator.

Decisions (user, 2026-12-24): while any chat is active, index only its repository or worktree; with no active chat, or none whose folder holds a solution, index everything. Default: a chat arriving mid-pass lets the solution in hand finish.

Resolve a chat folder to its git top level, match by worktree identity, include submodules; a folder outside every root is scanned too. Register project folders at scan time with a dirty flag (HEAD changes included) so changes to waiting solutions are not lost. Use a per-solution priority queue that rechecks active folders between solutions. A manual re-index overrides the filter.

Failing tests first: one active folder indexes only its solutions, others wait; a change elsewhere is indexed when the chat ends; a new chat goes ahead mid-pass; a second chat joins; one of two ends; pause with a chat change; folder without a solution indexes all.

Files: IndexCoordinator.cs, CodeIndexHostedService.cs.

Done: tests pass; live, with one server process and one chat, only that repo's databases are written.
