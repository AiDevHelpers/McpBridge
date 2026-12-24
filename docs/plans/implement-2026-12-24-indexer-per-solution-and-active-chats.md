# Implement: Indexer: one database per solution, and index only what active chats work in
Plan: docs/plans/2026-12-24-indexer-per-solution-and-active-chats.md
Worktree: F:\source\McpBridge-wt\indexer-deadlock
Branch: feat/indexer-per-solution

## Unit 1: One database per repository and solution

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Decisions (user, 2026-12-24): one database per solution, matched by repo; a linked worktree shares the main worktree's database; a submodule is its own repo; stale data is deleted.

Key: main-equivalent full solution path. For a submodule solution use the superproject's main worktree plus the submodule-relative path, never the gitdir. Cache the solution-to-database mapping; a git failure must not silently change the key. Remove the roots parameter and update callers (IndexCoordinator, CodeIndexTools) and docs/ide-bridge.md.

Open cost: run migrations and ANALYZE once per path per process, open queries without them, close idle writers.

Cleanup: each pass deletes entries whose solution file is gone; the old per-root .db files are deleted once replaced.

Failing tests first: two solutions under one root differ; worktree equals main; submodule inside a linked worktree equals main's submodule; same file name in two repos differs; git failure; two worktrees sharing a file keep separate results; a removed solution's entries go. Replace the existing test that A.sln and B.slnx share a file.

Done: tests pass; a live pass writes one file per solution and the old file is gone.

## Unit 2: List every solution at once with total files, indexed files and status

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Decisions (user, 2026-12-24): a solution appears as soon as it is found, with total files, indexed files and status (queued, indexing, done, failed, waiting for a chat); one row per solution, worktrees folded in.

Scan all roots, worktrees and active chat folders first and publish every row as queued with the total unknown; count totals, then index. Status answers only from memory, never opening a database. A re-index request is queued and acknowledged at once. Catch failures per solution (a malformed .slnx included) and mark that row failed. New status fields decode as optional. Define precedence when two processes report one solution. Update grid rows in place.

Failing tests first: every solution listed before any finishes; status answers during a blocked pass and a re-index; bad .slnx then good one; old-format reply still decodes; rows show total, indexed and status.

Files: IndexCoordinator.cs, CodeIndex.cs, IndexerAdminWire.cs, IndexerAdmin.cs, IndexerViewModel.cs, the Indexer page, Tray Strings.resx.

Done: tests pass; live, the list is filled within seconds of a restart.

## Unit 3: Know which folders active chats work in

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Decisions (user, 2026-12-24): a chat's scope is its repository or worktree, submodules included; a chat with no tool call for 30 minutes is inactive until its next call.

Only the HTTP server hosts tools; the folder arrives per request in X-AiDev-Folder. The shim sends the folder even without a chat id and ends its session on exit. Never fall back to the server's own directory. Key by MCP session id. The interface (active folders plus a change event) lives in CodeIndexHelper.

Failing tests first: a session with a folder appears; ending or idling removes it; no header gives nothing; two chats on one folder, one ends; one chat with two sessions; a submodule folder resolves to its repository; the change event fires.

Files: CodeIndexHelper (interface), MCP/Core (service, registration), MCP/Shim, Tray/MCP.Http.

Done: tests pass.

## Unit 4: Index only what active chats work in

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Decisions (user, 2026-12-24): while any chat is active, index only its repository or worktree; with no active chat, or none whose folder holds a solution, index everything. Default: a chat arriving mid-pass lets the solution in hand finish.

Resolve a chat folder to its git top level, match by worktree identity, include submodules; a folder outside every root is scanned too. Register project folders at scan time with a dirty flag (HEAD changes included) so changes to waiting solutions are not lost. Use a per-solution priority queue that rechecks active folders between solutions. A manual re-index overrides the filter.

Failing tests first: one active folder indexes only its solutions, others wait; a change elsewhere is indexed when the chat ends; a new chat goes ahead mid-pass; a second chat joins; one of two ends; pause with a chat change; folder without a solution indexes all.

Files: IndexCoordinator.cs, CodeIndexHostedService.cs.

Done: tests pass; live, with one server process and one chat, only that repo's databases are written.
