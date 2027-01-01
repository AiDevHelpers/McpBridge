# Implement: Plugin host readiness: what plans B and later need from the host
Plan: docs/plans/2026-12-29-plugin-host-readiness.md
Worktree: F:\source\McpBridge-wt\plugin-host-readiness
Branch: feat/plugin-host-readiness

Use the AiDevHelpers MCP tools for every step they cover, in the preferred IDE (ide_get_preferred; when none is stored, the IDE that has the solution open, else Visual Studio).

Build a changed project as soon as no other step or running unit will change it, or a project it uses, before its next test. Build only the changed projects and the test projects they affect, once, then test without building again. Clean and rebuild the solution only when an error blocks the work and a normal build cannot clear it.

## Unit 1: Manifest schema 4 and host-provided contracts (repo: AiDevHelpers.Plugins, McpBridge)

Depends on plan E (schema 3, staged manifest generation). Order: E, this plan, then B. Plugins load only in the Http host. See docs/plans/review-2026-12-29-plugin-plans.md. A plugin cannot be given a host service today: a required contract with no providing plugin is skipped as MissingContract.

- [ ] Failing test: a built-in fixture plugin makes a real call to a host-provided contract through PluginContractGate and it is allowed.
- [ ] Schema 4: per-tool time limit, replaced core category, required host contracts, model capability; 3 still loads, 4 content declared as 3 is refused.
- [ ] Host-provided contracts in loader, resolver and test host, for built-ins only; a host provider has no policy entry, so the gate uses the caller's mode only.
- [ ] Host contract ids are reserved: a plugin that Provides one is refused (also in the list command).
- [ ] Done: tests for user and dev folder refusal and reserved ids; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 2: The shim relays concurrently (repo: McpBridge)

The shim awaits each forward before reading the next line, so during a long call cancel, ping and other calls never arrive, and a late reply is cut off by HttpClient's 100 s default.

- [ ] Failing test: a second call completes while a first is still running.
- [ ] Relay concurrently with serialized stdout; serialize session recovery (SessionId, re-approval, reopen) so two calls hitting a 401 or restart give one prompt and one session.
- [ ] No cut-off for a running call: test with an injectable timeout and a fake server that delays the headers.
- [ ] Tests: notifications/cancelled reaches the server, initialize ordering kept, restart reconnects.
- [ ] Done: shim tests pass; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 3: Per-tool time limits for long calls (repos: AiDevHelpers.Plugins, McpBridge)

Plugin calls stop at 2 minutes and three timeouts block the plugin; container exec and wsl run allow 600 s, builds and gates run longer. The SDK already binds progress and CancellationToken; add no new interface unless a test shows they fail.

- [ ] Failing test: a tool declaring a longer limit runs past 2 minutes (fake clock) and completes.
- [ ] Manifest and attribute limit, capped at 30 minutes; undeclared tools keep 2 minutes.
- [ ] Long calls may hold at most 3 of the 4 slots; the next is refused with a code; test a timed-out call that ignores cancellation.
- [ ] Tests for progress, client cancel not counted toward the block, over cap, result size cap.
- [ ] Done: tests pass; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 4: Updates wait for long calls (repo: McpBridge)

Depends on unit 3. User decision: an update waits, up to 30 minutes. McpUpdateDrain calls control.Hold() first, which kills MCP.Http, and the Host cannot see running calls.

- [ ] Failing test: with a long call running, apply does not call Hold until the call ends.
- [ ] Add an authenticated Host to MCP.Http channel: running long calls, refuse new long calls while draining; only the Host account may use it.
- [ ] Wait before Hold(); the tray shows what it is waiting for and can ask the Host to apply now.
- [ ] At the limit apply anyway and record the cut call.
- [ ] Done: tests for no call, finishing call, limit reached, unauthenticated channel use; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 5: Shared process library for plugins (repos: AiDevHelpers.ProcessHelpers, AiDevHelpers.Plugins, McpBridge)

ProcessHelpers already has CommandRunner with output cap, timeout and tree kill; share it, create no new types. Built-ins build against the pinned submodule; no package release.

- [ ] Failing test: a fixture plugin shipping a stale copy of the assembly still uses the host's.
- [ ] Name the assembly in PluginLoadContext's shared list and in plan E's staged-output exclusion list.
- [ ] Load satellite resource assemblies for plugins (hash-listed in the manifest) with a non-English fixture test.
- [ ] Done: fixture runs a process, a timeout kills the child tree; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 6: Per-call audit log, diagnostic (repo: McpBridge)

User decision: a diagnostic log in the user profile, not tamper-evident; say so in the docs. Units 7 and 8 write to it.

- [ ] Failing test: one plugin call writes one record with plugin, tool, level, policy decision, approval result, outcome, duration.
- [ ] try/finally around the whole pipeline; PluginTool and the contract gate report a result code into the call's audit state, because busy, blocked, timed out and declined return as ordinary error results.
- [ ] Records for contract calls; an entry point elevation and model calls use.
- [ ] No argument values: argument names and an HMAC with a per-install key; cap the client-supplied tool name.
- [ ] %LOCALAPPDATA%\AiDevHelpers\logs\audit, daily, 30 days, pruned on day change, safe across processes; file tools refuse that folder; a write failure never fails the call.
- [ ] Done: tests for each refusal path, two processes, rotation; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 7: Elevation contract offered by the host (repos: AiDevHelpers.Plugins, McpBridge)

Depends on units 1, 3 and 6. The broker, pins and approvals stay in the host. Not a security boundary (in-process code can start programs), so built-ins only.

- [ ] Failing test: a fixture plugin's run request produces a Critical ticket showing plugin, repo, script and every argument, and runs only after approval.
- [ ] Operations: run an approved script and verify; no approve, register or secrets.
- [ ] A ticket on every run; refused under deny or with no approval channel. Mark the contract scope dead when the call ends and check it again at invocation, including for a ticket already obtained.
- [ ] Only tools with a long limit may call it; pass the call's own limit instead of ProcessElevRunner's fixed 10 minutes; on cancel or timeout report that the script may still be running.
- [ ] Done: tests for declined, denied plugin, ticket then late invoke, run over 10 minutes (fake runner), unpinned script, broker not running, audit record; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 8: Model access offered by the host (repos: AiDevHelpers.Plugins, McpBridge)

Depends on units 1 and 6. wsl do needs a model. User decision: any configured backend, with a secret scan and an audit record.

- [ ] Failing test: a fixture plugin gets a completion for a system and a user text from a fake server.
- [ ] Text in and out only, size cap, cancellation, host timeout and per-plugin concurrency limit; the host picks backend and model; no endpoint or key reaches the plugin.
- [ ] Requires the manifest capability; prompts holding a detected secret are refused with a code; the audit record names the plugin and whether the backend is remote.
- [ ] Distinct codes for unreachable and no model.
- [ ] Done: tests for each refusal; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 9: Release the Plugins packages (repo: AiDevHelpers.Plugins)

Depends on units 1, 3, 5, 7 and 8, which add public API to that repo.

- [ ] Public API baseline updated and the compatibility tests pass.
- [ ] One release; merging to main only with the user's approval.
- [ ] Done: the packages are published and McpBridge pins that commit.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 10: Carry category policy over to plugin ids (repo: McpBridge)

User decision: a moved helper keeps the category's mode. MCP.Http cannot write the admin-only policy file, so the LocalSystem Host does the copy before it starts MCP.Http.

- [ ] Failing test: a policy with containers-wsl deny gives both new plugin ids deny.
- [ ] Read built-in manifests only; copy the replaced category's mode once, never looser, never over an existing entry; absent category gives the category default.
- [ ] Persist seeded ids in an admin-only file, so a removed entry is not seeded again.
- [ ] On a corrupt or unreadable policy seed nothing (do not use PolicyWriter.Read, which returns empty); take the policy lock.
- [ ] Keep the old category readable; never delete its entry. Only built-ins may name one.
- [ ] Done: tests for deny, request, allow, existing entry, remove then restart, corrupt file; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 11: BuiltIn plugin repo and packaging (repos: AiDevHelpers.Plugins.BuiltIn, McpBridge)

One repo, a folder per helper. Creating the public repo is hard to undo: ask the user first, naming repo and licence.

- [ ] After the yes: create it (default branch wip), add submodule external/Plugins.BuiltIn, add it to the plugin gate and CI checkout.
- [ ] One placeholder plugin, in Debug packages only, removed when B adds a real one.
- [ ] Failing test: the package holds Plugins\<name>\ and passes PluginVerifier.
- [ ] build-package.ps1 packs Abstractions from external/Plugins and builds the built-ins from the pinned commit.
- [ ] Done: package check passes; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 12: Installer ships and cleans built-ins (repo: McpBridge)

The staged updater already mirrors files and rolls back, and HostPluginTrust refuses user-writable or linked folders. service-install.ps1 copies over the old folder, so a removed built-in would stay and still load. After an apply the old Host code is still running, so it cannot seed for the new files.

- [ ] Failing test: after reinstall a removed built-in is gone.
- [ ] Clear $target\Plugins before copying; re-pin the script hash.
- [ ] After an update apply, do not start MCP.Http until the Host has restarted on the new files; seed (unit 10) then.
- [ ] Tests: seeding happens before MCP.Http starts after an update; rollback restores the set and leaves seeded entries harmless; user plugins untouched.
- [ ] Done: installer tests; lite gate.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 13: Verification on the installed server

Uses a test-only fixture plugin for long, elevation and model calls, installed under Program Files and removed afterwards. It replaces no category, so it needs an elevated enable.

- [ ] Back up policy.json and store.json; list the steps the person does (UAC, tray approvals, plugins enable and remove for the fixture).
- [ ] Install from local wip; run a call over 2 minutes with progress and a cancel through the shim.
- [ ] Elevation approved and declined, a model call, and their audit records.
- [ ] Upgrade with a category set to deny; a built-in removed on reinstall and on update; a rollback; an update during a long call.
- [ ] Restore the machine; record results. Done when all pass or each failure has a unit.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.
