# Plugin host readiness: what plans B and later need from the host
State: implementing
Change: Unit review findings and user decisions: diagnostic audit log, any configured model backend with secret scan and audit, updates wait for long calls.
Change: Second review: audit log before elevation and model, release after all Plugins changes, Host to MCP.Http channel, host provider handling in the contract gate, upgrade seeding order.
Branch: feat/plugin-host-readiness
Worktree: F:\source\McpBridge-wt\plugin-host-readiness

## Units

### Unit 1: Manifest schema 4 and host-provided contracts (repo: AiDevHelpers.Plugins, McpBridge)
Status: pending
Review: model=sonnet prompt=0d2990d378f9
[high] Built-in origin is not defined: derive origin only from the loader's own built-in root, never manifest content; test a spoofed id or field, and a path or junction into or out of the built-in folder. [high] Host contract policy is undefined: state the mode per host contract (the stricter of caller and contract); test that an Off or Ask caller is denied or prompted on a host call. [high] "Replaced core category" is undefined: restrict replacement to built-ins, refuse unknown or duplicate replacements, test refusals; unit 1 only parses and validates the field, carry-over is later. [high] The failing test only proves an allowed call: add denial tests (caller mode blocks it, contract not in required host contracts, caller is user or dev plugin). [medium] Assert the host handler was invoked and its result returned to the plugin. [medium] Name the reason for a user or dev plugin that Requires a host contract (distinct from MissingContract or whole-plugin refusal); test both folders. [medium] Define the reserved id set and comparison rule (case and version variants) once; use it in loader, resolver, test host and list command. [medium] Test each of the four schema 4 fields separately under schema 3; test 3 loads, 4 loads, 5 refused; test plan E staged manifest generation emits and round-trips schema 4. [medium] Specify bounds, default and host cap for per-tool time limit and model capability; validate only in unit 1; test zero, negative, huge and unknown values. [medium] A required host contract the host does not implement needs a distinct skip reason; also say how host providers take part in dependency ordering and cycle checks. [medium] Test host and loader must share one origin and resolution code; add a parity test. [low] Say what the list command reports for schema 4 host-contract plugins and test it. [low] Record the test failing before implementation, and state the expected failure is the missing feature, not a compile error or MissingContract from a broken fixture. QUESTION: Should a person be able to turn off or require approval for an individual host service (elevation, model access) for a built-in plugin, or is the calling plugin's mode the only control?

Depends on plan E (schema 3, staged manifest generation). Order: E, this plan, then B. Plugins load only in the Http host. See docs/plans/review-2026-12-29-plugin-plans.md. A plugin cannot be given a host service today: a required contract with no providing plugin is skipped as MissingContract.

- [ ] Failing test: a built-in fixture plugin makes a real call to a host-provided contract through PluginContractGate and it is allowed.
- [ ] Schema 4: per-tool time limit, replaced core category, required host contracts, model capability; 3 still loads, 4 content declared as 3 is refused.
- [ ] Host-provided contracts in loader, resolver and test host, for built-ins only; a host provider has no policy entry, so the gate uses the caller's mode only.
- [ ] Host contract ids are reserved: a plugin that Provides one is refused (also in the list command).
- [ ] Done: tests for user and dev folder refusal and reserved ids; lite gate.

### Unit 2: The shim relays concurrently (repo: McpBridge)
Status: pending

The shim awaits each forward before reading the next line, so during a long call cancel, ping and other calls never arrive, and a late reply is cut off by HttpClient's 100 s default.

- [ ] Failing test: a second call completes while a first is still running.
- [ ] Relay concurrently with serialized stdout; serialize session recovery (SessionId, re-approval, reopen) so two calls hitting a 401 or restart give one prompt and one session.
- [ ] No cut-off for a running call: test with an injectable timeout and a fake server that delays the headers.
- [ ] Tests: notifications/cancelled reaches the server, initialize ordering kept, restart reconnects.
- [ ] Done: shim tests pass; lite gate.

### Unit 3: Per-tool time limits for long calls (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending

Plugin calls stop at 2 minutes and three timeouts block the plugin; container exec and wsl run allow 600 s, builds and gates run longer. The SDK already binds progress and CancellationToken; add no new interface unless a test shows they fail.

- [ ] Failing test: a tool declaring a longer limit runs past 2 minutes (fake clock) and completes.
- [ ] Manifest and attribute limit, capped at 30 minutes; undeclared tools keep 2 minutes.
- [ ] Long calls may hold at most 3 of the 4 slots; the next is refused with a code; test a timed-out call that ignores cancellation.
- [ ] Tests for progress, client cancel not counted toward the block, over cap, result size cap.
- [ ] Done: tests pass; lite gate.

### Unit 4: Updates wait for long calls (repo: McpBridge)
Status: pending

Depends on unit 3. User decision: an update waits, up to 30 minutes. McpUpdateDrain calls control.Hold() first, which kills MCP.Http, and the Host cannot see running calls.

- [ ] Failing test: with a long call running, apply does not call Hold until the call ends.
- [ ] Add an authenticated Host to MCP.Http channel: running long calls, refuse new long calls while draining; only the Host account may use it.
- [ ] Wait before Hold(); the tray shows what it is waiting for and can ask the Host to apply now.
- [ ] At the limit apply anyway and record the cut call.
- [ ] Done: tests for no call, finishing call, limit reached, unauthenticated channel use; lite gate.

### Unit 5: Shared process library for plugins (repos: AiDevHelpers.ProcessHelpers, AiDevHelpers.Plugins, McpBridge)
Status: pending

ProcessHelpers already has CommandRunner with output cap, timeout and tree kill; share it, create no new types. Built-ins build against the pinned submodule; no package release.

- [ ] Failing test: a fixture plugin shipping a stale copy of the assembly still uses the host's.
- [ ] Name the assembly in PluginLoadContext's shared list and in plan E's staged-output exclusion list.
- [ ] Load satellite resource assemblies for plugins (hash-listed in the manifest) with a non-English fixture test.
- [ ] Done: fixture runs a process, a timeout kills the child tree; lite gate.

### Unit 6: Per-call audit log, diagnostic (repo: McpBridge)
Status: pending

User decision: a diagnostic log in the user profile, not tamper-evident; say so in the docs. Units 7 and 8 write to it.

- [ ] Failing test: one plugin call writes one record with plugin, tool, level, policy decision, approval result, outcome, duration.
- [ ] try/finally around the whole pipeline; PluginTool and the contract gate report a result code into the call's audit state, because busy, blocked, timed out and declined return as ordinary error results.
- [ ] Records for contract calls; an entry point elevation and model calls use.
- [ ] No argument values: argument names and an HMAC with a per-install key; cap the client-supplied tool name.
- [ ] %LOCALAPPDATA%\AiDevHelpers\logs\audit, daily, 30 days, pruned on day change, safe across processes; file tools refuse that folder; a write failure never fails the call.
- [ ] Done: tests for each refusal path, two processes, rotation; lite gate.

### Unit 7: Elevation contract offered by the host (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending

Depends on units 1, 3 and 6. The broker, pins and approvals stay in the host. Not a security boundary (in-process code can start programs), so built-ins only.

- [ ] Failing test: a fixture plugin's run request produces a Critical ticket showing plugin, repo, script and every argument, and runs only after approval.
- [ ] Operations: run an approved script and verify; no approve, register or secrets.
- [ ] A ticket on every run; refused under deny or with no approval channel. Mark the contract scope dead when the call ends and check it again at invocation, including for a ticket already obtained.
- [ ] Only tools with a long limit may call it; pass the call's own limit instead of ProcessElevRunner's fixed 10 minutes; on cancel or timeout report that the script may still be running.
- [ ] Done: tests for declined, denied plugin, ticket then late invoke, run over 10 minutes (fake runner), unpinned script, broker not running, audit record; lite gate.

### Unit 8: Model access offered by the host (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending

Depends on units 1 and 6. wsl do needs a model. User decision: any configured backend, with a secret scan and an audit record.

- [ ] Failing test: a fixture plugin gets a completion for a system and a user text from a fake server.
- [ ] Text in and out only, size cap, cancellation, host timeout and per-plugin concurrency limit; the host picks backend and model; no endpoint or key reaches the plugin.
- [ ] Requires the manifest capability; prompts holding a detected secret are refused with a code; the audit record names the plugin and whether the backend is remote.
- [ ] Distinct codes for unreachable and no model.
- [ ] Done: tests for each refusal; lite gate.

### Unit 9: Release the Plugins packages (repo: AiDevHelpers.Plugins)
Status: pending

Depends on units 1, 3, 5, 7 and 8, which add public API to that repo.

- [ ] Public API baseline updated and the compatibility tests pass.
- [ ] One release; merging to main only with the user's approval.
- [ ] Done: the packages are published and McpBridge pins that commit.

### Unit 10: Carry category policy over to plugin ids (repo: McpBridge)
Status: pending

User decision: a moved helper keeps the category's mode. MCP.Http cannot write the admin-only policy file, so the LocalSystem Host does the copy before it starts MCP.Http.

- [ ] Failing test: a policy with containers-wsl deny gives both new plugin ids deny.
- [ ] Read built-in manifests only; copy the replaced category's mode once, never looser, never over an existing entry; absent category gives the category default.
- [ ] Persist seeded ids in an admin-only file, so a removed entry is not seeded again.
- [ ] On a corrupt or unreadable policy seed nothing (do not use PolicyWriter.Read, which returns empty); take the policy lock.
- [ ] Keep the old category readable; never delete its entry. Only built-ins may name one.
- [ ] Done: tests for deny, request, allow, existing entry, remove then restart, corrupt file; lite gate.

### Unit 11: BuiltIn plugin repo and packaging (repos: AiDevHelpers.Plugins.BuiltIn, McpBridge)
Status: pending

One repo, a folder per helper. Creating the public repo is hard to undo: ask the user first, naming repo and licence.

- [ ] After the yes: create it (default branch wip), add submodule external/Plugins.BuiltIn, add it to the plugin gate and CI checkout.
- [ ] One placeholder plugin, in Debug packages only, removed when B adds a real one.
- [ ] Failing test: the package holds Plugins\<name>\ and passes PluginVerifier.
- [ ] build-package.ps1 packs Abstractions from external/Plugins and builds the built-ins from the pinned commit.
- [ ] Done: package check passes; lite gate.

### Unit 12: Installer ships and cleans built-ins (repo: McpBridge)
Status: pending

The staged updater already mirrors files and rolls back, and HostPluginTrust refuses user-writable or linked folders. service-install.ps1 copies over the old folder, so a removed built-in would stay and still load. After an apply the old Host code is still running, so it cannot seed for the new files.

- [ ] Failing test: after reinstall a removed built-in is gone.
- [ ] Clear $target\Plugins before copying; re-pin the script hash.
- [ ] After an update apply, do not start MCP.Http until the Host has restarted on the new files; seed (unit 10) then.
- [ ] Tests: seeding happens before MCP.Http starts after an update; rollback restores the set and leaves seeded entries harmless; user plugins untouched.
- [ ] Done: installer tests; lite gate.

### Unit 13: Verification on the installed server
Status: pending

Uses a test-only fixture plugin for long, elevation and model calls, installed under Program Files and removed afterwards. It replaces no category, so it needs an elevated enable.

- [ ] Back up policy.json and store.json; list the steps the person does (UAC, tray approvals, plugins enable and remove for the fixture).
- [ ] Install from local wip; run a call over 2 minutes with progress and a cancel through the shim.
- [ ] Elevation approved and declined, a model call, and their audit records.
- [ ] Upgrade with a category set to deny; a built-in removed on reinstall and on update; a rollback; an update during a long call.
- [ ] Restore the machine; record results. Done when all pass or each failure has a unit.
