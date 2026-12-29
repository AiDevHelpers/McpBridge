# Plugin host readiness: what plans B and later need from the host
State: draft
Change: Unit review findings and user decisions: diagnostic audit log, any configured model backend with secret scan and audit, updates wait for long calls.

## Units

### Unit 1: Manifest schema 4 and host-provided contracts (repo: AiDevHelpers.Plugins)
Status: pending

Depends on plan E (schema 3, staged manifest generation). Order: E, this plan, then B. Plugins load only in the Http host. See docs/plans/review-2026-12-29-plugin-plans.md. A plugin cannot be given a host service today: a required contract with no providing plugin is skipped as MissingContract.

- [ ] Failing test: a fixture plugin that requires a host-provided contract loads in the test host and gets it.
- [ ] Schema 4: per-tool time limit, replaced core category, required host contracts, model capability; 3 still loads, 4 content declared as 3 is refused.
- [ ] Host-provided contracts in loader, resolver and test host, limited to built-in plugins; a user or dev folder plugin that requires one is refused with a code.
- [ ] One release of the Plugins packages; merging to main only with the user's approval.
- [ ] Done: tests pass; lite gate.

### Unit 2: The shim relays concurrently (repo: McpBridge)
Status: pending

The shim awaits each forward before reading the next line, so during a long call cancel, ping and other calls never arrive, and a late reply is cut off by HttpClient's 100 s default.

- [ ] Failing test: a second call completes while a first is still running.
- [ ] Relay concurrently with serialized stdout; no 100 s cut-off for a running call.
- [ ] Tests: notifications/cancelled reaches the server, a call over 100 s returns, ordering of initialize is kept, a server restart still reconnects.
- [ ] Done: shim tests pass; lite gate.

### Unit 3: Per-tool time limits for long calls (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending

Plugin calls stop at 2 minutes and three timeouts block the plugin; container exec and wsl run allow 600 s, builds and gates run longer. The SDK already binds progress and CancellationToken, so add no new interface unless a test shows they fail.

- [ ] Failing test: a tool declaring a longer limit runs past 2 minutes (fake clock) and completes.
- [ ] Manifest and attribute limit, capped at 30 minutes; undeclared tools keep 2 minutes.
- [ ] Long calls may hold at most 3 of the 4 slots; the next is refused with a code; a timed-out call that ignores cancellation is tested.
- [ ] Tests for progress, client cancel not counted toward the block, over cap, result size cap.
- [ ] Done: tests pass; lite gate.

### Unit 4: Updates wait for long calls (repo: McpBridge)
Status: pending

User decision: an update waits, up to a limit, instead of killing the Http host under a running long call (McpUpdateDrain).

- [ ] Failing test: with a long call running, apply waits and then proceeds.
- [ ] Wait up to the 30-minute cap; show in the tray that the update is waiting and for what; new long calls are refused while draining.
- [ ] At the limit apply anyway and record the cut call; a user can apply now.
- [ ] Done: tests for no call, finishing call, limit reached; lite gate.

### Unit 5: Shared process library for plugins (repos: AiDevHelpers.ProcessHelpers, AiDevHelpers.Plugins, McpBridge)
Status: pending

ProcessHelpers already has CommandRunner with output cap, timeout and tree kill; share it, create no new types. Built-ins build against the pinned submodule; no package release.

- [ ] Failing test: a fixture plugin that ships a stale copy of the assembly still uses the host's.
- [ ] Name the assembly in PluginLoadContext's shared list and in plan E's staged-output exclusion list.
- [ ] Load satellite resource assemblies for plugins (hash-listed in the manifest) with a non-English fixture test.
- [ ] Done: fixture runs a process, a timeout kills the child tree; lite gate.

### Unit 6: Elevation contract offered by the host (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending

The broker, pins and approvals stay in the host. This is not a security boundary (in-process code can start programs), so it is built-in plugins only.

- [ ] Failing test: a fixture plugin's run request produces a Critical ticket showing plugin, repo, script and every argument, and runs only after approval.
- [ ] Operations: run an approved script and verify; no approve, register or secrets.
- [ ] A ticket on every run; refused under deny, with no approval channel, or after the originating call has ended (mark the contract scope dead).
- [ ] Only tools with a long limit may call it; on cancel or timeout report that the script may still be running.
- [ ] Done: tests for declined, denied plugin, late request, unpinned script, broker not running; lite gate.

### Unit 7: Model access offered by the host (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending

wsl do needs a model. User decision: any configured backend, local or not, with a secret scan and an audit record.

- [ ] Failing test: a fixture plugin gets a completion for a system and a user text from a fake server.
- [ ] Text in and out only, size cap, cancellation, host timeout and per-plugin concurrency limit; the host picks backend and model; no endpoint or key reaches the plugin.
- [ ] Requires the manifest capability; prompts holding a detected secret are refused with a code; the audit record names plugin and whether the backend is remote.
- [ ] Distinct codes for unreachable and no model.
- [ ] Done: tests for each refusal; lite gate.

### Unit 8: Per-call audit log, diagnostic (repo: McpBridge)
Status: pending

User decision: a diagnostic log in the user profile, not tamper-evident; say so in the docs.

- [ ] Failing test: one plugin call writes one record with plugin, tool, level, policy decision, approval result, outcome, duration.
- [ ] Wrap the whole call pipeline in try/finally so refusals in CallToolStages, plugin busy, blocked and timeout, and exceptions are all recorded; also contract, elevation and model calls.
- [ ] No argument values: argument names and an HMAC with a per-install key; cap the client-supplied tool name.
- [ ] %LOCALAPPDATA%\AiDevHelpers\logs\audit, daily, 30 days, pruned on day change, safe across processes; file tools refuse that folder; a write failure never fails the call.
- [ ] Done: tests for each refusal path, two processes, rotation; lite gate.

### Unit 9: Carry category policy over to plugin ids (repo: McpBridge)
Status: pending

User decision: a moved helper keeps the category's mode. MCP.Http cannot write the admin-only policy file, so the LocalSystem Host does the copy before it starts MCP.Http.

- [ ] Failing test: a policy with containers-wsl deny gives both new plugin ids deny.
- [ ] Read built-in manifests only; copy the replaced category's mode once, never looser, never over an existing entry; absent category gives the category default.
- [ ] Persist seeded ids in an admin-only file, so a removed entry is not seeded again.
- [ ] On a corrupt or unreadable policy seed nothing (do not use PolicyWriter.Read, which returns empty); take the policy lock.
- [ ] Keep the old category readable; never delete its entry. Only built-ins may name one.
- [ ] Done: tests for deny, request, allow, existing entry, remove then restart, corrupt file; lite gate.

### Unit 10: BuiltIn plugin repo and packaging (repos: AiDevHelpers.Plugins.BuiltIn, McpBridge)
Status: pending

One repo, a folder per helper. Creating the public repo is hard to undo: ask the user first, naming repo and licence.

- [ ] After the yes: create it (default branch wip), add submodule external/Plugins.BuiltIn, add it to the plugin gate and CI checkout.
- [ ] One placeholder plugin, included in Debug packages only, removed when B adds a real one.
- [ ] Failing test: the package holds Plugins\<name>\ and passes PluginVerifier.
- [ ] build-package.ps1 packs Abstractions from external/Plugins and builds the built-ins from the pinned commit.
- [ ] Done: package check passes; lite gate.

### Unit 11: Installer ships and cleans built-ins (repo: McpBridge)
Status: pending

The staged updater already mirrors files and rolls back, and HostPluginTrust already refuses user-writable or linked folders. service-install.ps1 copies over the old folder, so a removed built-in would stay and still load.

- [ ] Failing test: after reinstall a removed built-in is gone.
- [ ] Clear $target\Plugins before copying; re-pin the script hash.
- [ ] Tests: after an update the Host seeds (unit 9) before it releases MCP.Http; rollback restores the set and leaves seeded entries harmless; user plugins untouched.
- [ ] Done: installer tests; lite gate.

### Unit 12: Verification on the installed server
Status: pending

Uses a separate test-only fixture plugin for long, elevation and model calls, installed under Program Files and removed afterwards.

- [ ] Back up policy.json and store.json; list the steps the person does (UAC, tray approvals).
- [ ] Install from local wip; run a call over 2 minutes with progress and a cancel through the shim.
- [ ] Elevation approved and declined, a model call, and their audit records.
- [ ] Upgrade with a category set to deny; a built-in removed on reinstall and on update; a rollback; an update during a long call.
- [ ] Restore the machine; record results. Done when all pass or each failure has a unit.
