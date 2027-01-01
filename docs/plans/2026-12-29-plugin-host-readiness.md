# Plugin host readiness: what plans B and later need from the host
State: implementing
Change: Unit review findings and user decisions: diagnostic audit log, any configured model backend with secret scan and audit, updates wait for long calls.
Change: Second review: audit log before elevation and model, release after all Plugins changes, Host to MCP.Http channel, host provider handling in the contract gate, upgrade seeding order.
Change: User decision: each host service (elevation, model access) for a built-in plugin gets its own policy item, so it can be denied or prompted separately from the calling plugin mode. Unit 1 rewritten to fold in the review findings.
Change: Unit 1 done. Folded in its decisions: the host handler test (aidevhelpers.elevation called by a built-in through the gate) moved to unit 7; host-service modes are Allow, Request and Deny; host contract ids come from the one registry (aidevhelpers.elevation, aidevhelpers.model).
Concurrency: 52be812d4756
Branch: feat/plugin-host-readiness
Worktree: F:\source\McpBridge-wt\plugin-host-readiness

## Units

### Unit 1: Unit 1: Manifest schema 4 and host-provided contracts (repo: AiDevHelpers.Plugins, McpBridge)
Status: done
Review: model=sonnet prompt=6f5c6b9bb004
[high] Mode order and fail-closed defaults are undefined: define a total order (Off, Ask, Request, Deny, Allow), effective mode = the stricter of caller and host item, and fail closed on a missing, unknown or corrupt item. [high] The host handler must learn caller identity from the host; bind caller id and origin in PluginContractGate; apply the stricter mode across the whole call chain; test relay (user -> built-in wrapper -> host) is refused. [high] Specify each mode's outcome (Off denies, Ask prompts, Request prompts per call, Allow runs) and whether approving the outer call covers the host call; test approved prompt, rejected prompt, timeout, and no client able to prompt, separately. [high] Built-in root trust: canonicalize the final target of every loaded file; require containment with a separator boundary; cover symlinks, junctions on the root or a parent, 8.3 names, case, UNC and \\?\ forms, sibling prefixes, linked files inside the folder; state the ACL assumption; one test each. [medium] State what the loader does with schema 4 fields before units 3, 7, 8 and 10 enforce them (model and elevation host contracts report HostContractNotImplemented); confirm no shipped build relies on an unenforced limit. [medium] Define the limit type and unit; refuse above 30 minutes; test 1 unit, exactly 30 min, 30 min + 1, overflow, non-integer, string, null. [medium] Decide whether unknown manifest properties are refused under schema 4; test a misspelled property (requiredHostContract). [medium] Refusal scope: whole plugin; assert exact skip reason per case; pair each negative with a valid control differing only in that field. [medium] Replacement duplicates: a repeated key in one manifest, and two built-ins naming one category; refuse both plugins, deterministic, load-order independent; name the core category list source and its case rule. [medium] Reserved-id normalization: ASCII-only ids, strip version, trim whitespace, no Unicode lookalikes; test Elevation/1, elevation/2, bare elevation, whitespace, lookalikes for Provides and Requires; built-in Providing a reserved id refused. [medium] Test HostContractNotForUserPlugins and HostContractNotImplemented for user and dev origin, assert not MissingContract; origin check first. [medium] Dependency ordering and cycle tests with host providers; transitive skip for a dependent of a refused plugin. [medium] Default-applied tests: per-tool limit exactly 2 minutes; schema 4 with no new fields; schema 3 unchanged. [medium] Loader and test host parity over the same refusal matrix; list output test for schema 4; test that plugins load only in the Http host. [medium] Policy matrix for host services: caller permits/item request; caller off/item permits; per-contract independence (deny elevation/1 leaves model/1 alone); policy change applied after load. [low] Merge order: contracts repo first, then McpBridge pointer and package bump; an old host refuses schema 4 cleanly. [low] Done: lite gate in AiDevHelpers.Plugins and McpBridge; saved failing test output recorded. QUESTION: Default for new host-service policy items on install or upgrade. ANSWERED: inherit the calling plugin's mode.
Commit: 0ba21c1d

Depends on plan E (schema 3, staged manifest generation). Order: E, this plan, then B. Plugins load only in the Http host.

Origin: a built-in is decided only by the loader's own built-in root, never by manifest content. Host contracts are offered to built-ins only.
Policy per host service: each host contract (elevation/1, model/1 and the later ones) has its own policy item. The effective mode is the stricter of the calling plugin's mode and that item. A host contract can be set to deny or request.
Replaced core category: schema 4 may name one core category it replaces. Only built-ins may name one. Unknown or duplicate replacements are refused. Unit 1 only parses and validates the field; carry-over is unit 10.
Schema 4 fields: per-tool time limit (bounded: default 2 minutes, host cap 30 minutes, zero, negative, huge and unknown values refused), replaced core category, required host contracts, model capability (enum, unknown refused). Validation only in unit 1, enforcement in units 3 and 7 and 8.
Reserved host contract ids: one registry, compared case-insensitively and with no version suffix. Used by loader, resolver, test host and list command. A plugin that Provides a reserved id is refused.
A user or dev plugin that Requires a host contract gets its own skip reason (HostContractNotForUserPlugins), distinct from MissingContract. A required host contract the host does not implement gets HostContractNotImplemented. Host providers take part in dependency ordering and cycle checks like any provider.
Loader and test host share one origin and resolution code, with a parity test.
The list command reports schema 4 and host contracts per plugin.

Tests (write first and record them failing; the expected failure is the missing feature, not a compile error or a MissingContract from a broken fixture):
- [ ] Built-in fixture plugin calls a host contract through PluginContractGate; the host handler is invoked and its result returned to the plugin; the call is allowed when mode permits.
- [ ] Denial: caller mode Off or Ask is denied or prompted on a host call; host-service item deny blocks it; the contract not listed as required is refused; a user or dev plugin calling it is refused.
- [ ] Spoofing: a manifest id or field that claims built-in origin in a user or dev folder gets no host contracts; a junction or path into or out of the built-in root is refused.
- [ ] Each of the four schema 4 fields tested separately under schema 3 (refused); schema 3 loads; schema 4 loads; schema 5 refused; plan E staged manifest generation emits and round-trips schema 4.
- [ ] Limits: zero, negative, huge, unknown capability refused; default applied when absent.
- [ ] Replacement: non-built-in replacement refused; unknown category refused; duplicate refused.
- [ ] Reserved ids: exact and case variants refused in loader, resolver, test host and list command.
- [ ] Done: lite gate green.

### Unit 2: The shim relays concurrently (repo: McpBridge)
Status: done
Review: model=sonnet prompt=b9e4f71d44a4
[high] The loop in Program.cs awaits each forward, so a second call cannot start; a relay-only test passes today -- extract the read/dispatch loop into StdioPump (TextReader in, write out) and test through it. [high] HttpClient timeout throws TaskCanceledException, which ForwardCoreAsync does not catch (only HttpRequestException) -- wrap each call so an unexpected exception gets a JSON-RPC error for its id; test one failing call while others complete. [high] Timeout Infinite on the shared client also covers /register and /token -- use a separate client for auth or keep a per-request limit there; a hung refresh holds the auth lock. [high] Concurrent 404s: ReopenSessionAsync clears SessionId, so other calls send without a session -- one reopen gate; publish the new id only after initialized is sent; a call sent on a stale session retries without reopening. [high] Concurrent 401s: ShimAuthorizer lock only queues them, so each waiter refreshes again -- single-flight keyed on the token that got the 401; if the token changed, retry without a new approval. [medium] Recovery does not chain: a 404 on the retry after reauth, or a 401 on the replayed initialize, is not handled; a failed reopen leaves SessionId null forever -- one recovery routine with a needs-reopen state and tests for both. [medium] initialize and notifications/initialized are forwarded inline (awaited before the next line); everything else concurrently -- test that no later request is sent before the delayed initialize reply, and later requests carry the session id and owner key. [medium] EOF with calls still running is not covered -- drain briefly, cancel the rest, then send DELETE; test EOF with a call that never answers. [medium] Serialized stdout has no test -- add a test where two replies are written at once into a writer that fails on overlapping writes; assert whole lines. [medium] A delayed-header test with an injected timeout does not prove production has no timeout -- also assert the production factory's timeout on /mcp. [medium] Add tests: two concurrent calls get 404 and exactly one initialize is replayed, both succeed; two concurrent 401s give one ReauthorizeAsync, both succeed; a refused case gives one prompt. Hold the requests at a barrier; make the fake server thread-safe. [medium] The cancel test must send notifications/cancelled through the loop while the first call is held, and assert the server receives it before that call is released. [low] AccessTokenAsync shares the lock held for up to 2 minutes of approval, so ping and cancel stall -- accept and document, or do not hold the lock while waiting for the person. [low] A cancel that arrives while its request waits on reauth or reopen is sent first and ignored, so the call then runs -- remember cancelled ids and do not send or retry them; add a test.
Commit: 86a891f7
Depends: none

Depends: none

The shim awaits each forward before reading the next line, so during a long call cancel, ping and other calls never arrive, and a late reply is cut off by HttpClient's 100 s default.

- [ ] Failing test: a second call completes while a first is still running.
- [ ] Relay concurrently with serialized stdout; serialize session recovery (SessionId, re-approval, reopen) so two calls hitting a 401 or restart give one prompt and one session.
- [ ] No cut-off for a running call: test with an injectable timeout and a fake server that delays the headers.
- [ ] Tests: notifications/cancelled reaches the server, initialize ordering kept, restart reconnects.
- [ ] Done: shim tests pass; lite gate.

### Unit 3: Per-tool time limits for long calls (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending
Depends: 2

Depends: 1, 2

Plugin calls stop at 2 minutes and three timeouts block the plugin; container exec and wsl run allow 600 s, builds and gates run longer. The SDK already binds progress and CancellationToken; add no new interface unless a test shows they fail.

- [ ] Failing test: a tool declaring a longer limit runs past 2 minutes (fake clock) and completes.
- [ ] Manifest and attribute limit, capped at 30 minutes; undeclared tools keep 2 minutes.
- [ ] Long calls may hold at most 3 of the 4 slots; the next is refused with a code; test a timed-out call that ignores cancellation.
- [ ] Tests for progress, client cancel not counted toward the block, over cap, result size cap.
- [ ] Done: tests pass; lite gate.

### Unit 4: Updates wait for long calls (repo: McpBridge)
Status: pending
Depends: 3

Depends: 3

Depends on unit 3. User decision: an update waits, up to 30 minutes. McpUpdateDrain calls control.Hold() first, which kills MCP.Http, and the Host cannot see running calls.

- [ ] Failing test: with a long call running, apply does not call Hold until the call ends.
- [ ] Add an authenticated Host to MCP.Http channel: running long calls, refuse new long calls while draining; only the Host account may use it.
- [ ] Wait before Hold(); the tray shows what it is waiting for and can ask the Host to apply now.
- [ ] At the limit apply anyway and record the cut call.
- [ ] Done: tests for no call, finishing call, limit reached, unauthenticated channel use; lite gate.

### Unit 5: Shared process library for plugins (repos: AiDevHelpers.ProcessHelpers, AiDevHelpers.Plugins, McpBridge)
Status: pending
Review: model=sonnet prompt=963ab4f51708
[high] Satellites cannot be hash-listed today: the plugin.xsd FileName pattern forbids path separators (de\X.resources.dll). -- add a satellite element with culture, file and hash in the xsd, reader, model, PublicAPI, ManifestTool and PluginVerifier (which skips *.resources.dll). [high] PluginActivator.PluginLoadContext.Load keys on Name + ".dll" and ignores CultureName, so a verified satellite would never load. -- resolve culture requests by (culture, name) from verified bytes, before the shared and family rules; keys must not collide across cultures. [high] The Plugins repo has no ProcessHelpers submodule, and Plugins.Cli (SmokeRunner) and Plugins.Testing do not reference it. A plugin with the DLL excluded fails with FileNotFound at first JIT use. -- decide where the fixture and tests live (McpBridge is simplest) and how plugins dev and the test host get the assembly. [medium] shared is the contract dictionary; the name belongs next to the unconditional AiDevHelpers.Plugins.Abstractions check in Load. The staged-output exclusion list is IsHostProvided in ManifestTool/Program.cs -- name it there. [medium] The stale-copy test can pass wrongly (an identical copy behaves the same; an unused type is never loaded; an unlisted DLL refuses the plugin). -- list the stale DLL with its hash, make it observably different, have a tool call a CommandRunner member, assert the load context is Default and it is the host's instance. Record it failing first. [medium] Missing test for the ManifestTool exclusion. -- stage a fixture referencing ProcessHelpers; assert the DLL is neither in the folder nor in plugin.xml, and that it still loads and runs. [medium] A contract assembly named AiDevHelpers.ProcessHelpers is looked up in shared first; ContractHost.Check refuses it only if the host already loaded the real one into Default. -- reserve the name explicitly and test it. [medium] Version skew is silent: the assembly comes from "1.0-alpha" and the host copy always wins, so a plugin built against a newer API gets MissingMethodException at call time. -- state that built-ins are pinned to the host's commit; check that in unit 11. [medium] Satellite tests are too weak if they check one string. -- add: translated value differs from neutral; de-DE falls back to de; unlisted, wrong-hash and missing-file cases each behave as decided; ManifestTool round trip; the context still unloads. SatelliteResourceAssembliesAreNotLoadedSoNotRefused (PluginVerifierTests.cs:116) must change. [medium] The timeout-kills-tree test passes if only the direct child dies. -- spawn a grandchild, record both PIDs, assert both exit; test that cancelling the call kills the tree; test that the output cap sets StdOutTruncated. [low] Sharing the assembly shares ProgressContext.Current, so plugin CommandRunner heartbeats reach the host call's sink, and its public types become plugin surface. -- note it and coordinate with unit 3. [low] CommandRunner's default timeout is 10 minutes, while a plugin tool's is 2. -- the fixture passes the call's CancellationToken. [low] The unit lists the ProcessHelpers repo but describes no change there. -- drop it or say what changes; the lite gate covers Plugins and McpBridge. QUESTION: Should an unlisted satellite (allowed and never loaded today) now refuse the whole plugin, or be ignored and left unloaded? QUESTION: Should the host ProcessHelpers be shared with user and dev plugins too, or only built-ins? The load-context name applies to all plugins, and user-plugin authors have no package to build against.
Depends: none

Depends: none

ProcessHelpers already has CommandRunner with output cap, timeout and tree kill; share it, create no new types. Built-ins build against the pinned submodule; no package release.

- [ ] Failing test: a fixture plugin shipping a stale copy of the assembly still uses the host's.
- [ ] Name the assembly in PluginLoadContext's shared list and in plan E's staged-output exclusion list.
- [ ] Load satellite resource assemblies for plugins (hash-listed in the manifest) with a non-English fixture test.
- [ ] Done: fixture runs a process, a timeout kills the child tree; lite gate.

### Unit 6: Per-call audit log, diagnostic (repo: McpBridge)
Status: pending
Depends: 3

Depends: 1, 3

User decision: a diagnostic log in the user profile, not tamper-evident; say so in the docs. Units 7 and 8 write to it.

- [ ] Failing test: one plugin call writes one record with plugin, tool, level, policy decision, approval result, outcome, duration.
- [ ] try/finally around the whole pipeline; PluginTool and the contract gate report a result code into the call's audit state, because busy, blocked, timed out and declined return as ordinary error results.
- [ ] Records for contract calls; an entry point elevation and model calls use.
- [ ] No argument values: argument names and an HMAC with a per-install key; cap the client-supplied tool name.
- [ ] %LOCALAPPDATA%\AiDevHelpers\logs\audit, daily, 30 days, pruned on day change, safe across processes; file tools refuse that folder; a write failure never fails the call.
- [ ] Done: tests for each refusal path, two processes, rotation; lite gate.

### Unit 7: Elevation contract offered by the host (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending
Depends: 3, 6

Depends: 1, 3, 6

Depends on units 1, 3 and 6. The broker, pins and approvals stay in the host. Not a security boundary (in-process code can start programs), so built-ins only. Its own policy item (unit 1). Contract id aidevhelpers.elevation from the unit 1 registry. Modes: Allow runs, Request prompts on each call, Deny refuses.

- [ ] Handler test (moved from unit 1): a built-in calls aidevhelpers.elevation through PluginContractGate; the host handler runs and its result returns to the plugin; a user plugin calling it is refused; Request with no approval channel is refused.
- [ ] Failing test: a fixture plugin's run request produces a Critical ticket showing plugin, repo, script and every argument, and runs only after approval.
- [ ] Operations: run an approved script and verify; no approve, register or secrets.
- [ ] A ticket on every run; refused under deny or with no approval channel. Mark the contract scope dead when the call ends and check it again at invocation, including for a ticket already obtained.
- [ ] Only tools with a long limit may call it; pass the call's own limit instead of ProcessElevRunner's fixed 10 minutes; on cancel or timeout report that the script may still be running.
- [ ] Done: tests for declined, denied plugin, ticket then late invoke, run over 10 minutes (fake runner), unpinned script, broker not running, audit record; lite gate.

### Unit 8: Model access offered by the host (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending
Depends: 6, 7

Depends: 1, 6, 7

Depends on units 1 and 6. wsl do needs a model. User decision: any configured backend, with a secret scan and an audit record. Its own policy item (unit 1). Contract id aidevhelpers.model from the unit 1 registry. Modes: Allow runs, Request prompts on each call, Deny refuses.

- [ ] Failing test: a fixture plugin gets a completion for a system and a user text from a fake server.
- [ ] Text in and out only, size cap, cancellation, host timeout and per-plugin concurrency limit; the host picks backend and model; no endpoint or key reaches the plugin.
- [ ] Requires the manifest capability; prompts holding a detected secret are refused with a code; the audit record names the plugin and whether the backend is remote.
- [ ] Distinct codes for unreachable and no model.
- [ ] Done: tests for each refusal; lite gate.

### Unit 9: Release the Plugins packages (repo: AiDevHelpers.Plugins)
Status: pending
Depends: 3, 5, 7, 8

Depends: 1, 3, 5, 7, 8

Depends on units 1, 3, 5, 7 and 8, which add public API to that repo.

- [ ] Public API baseline updated and the compatibility tests pass.
- [ ] One release; merging to main only with the user's approval.
- [ ] Done: the packages are published and McpBridge pins that commit.

### Unit 10: Carry category policy over to plugin ids (repo: McpBridge)
Status: pending
Review: model=sonnet prompt=30f66d548146
[high] Unit 1 is marked done, but its replacement refusals (non-built-in, unknown category, duplicate) are not implemented: Replaces is only parsed (PluginManifestReader.cs:185/229), nothing reads it, and the schema 4 test accepts Replaces="acme.containers". -- add the checks and tests first, or move them into unit 10; at minimum seed only for an exact, case-sensitive core category, never server-control. [high] Unit 1's review refuses two built-ins naming one category; unit 10 and plan B need Container and WSL both to replace containers-wsl. -- allow several built-ins per category (one category per manifest) and correct the unit 1 text (see question). [high] Reusing PolicyWriter.ReadInto can loosen: a null value reads as allow (MCP.Http treats it as Request), and a non-object categories reads as empty, so allow gets seeded. A non-object root or numeric value throws InvalidOperationException, which Apply does not catch. -- write a strict read: any bad shape seeds nothing; a null or unknown mode becomes request. Test each shape. [high] Seeding runs in Host startup, so an exception stops the Host; Locked rethrows after about 5 s of contention. -- make it a hosted service between StartupUpdateService and McpSupervisor that catches, logs and returns; on failure record no ids as seeded. [medium] Absent category or no policy.json: a plugin tool with no entry is denied (ToolPolicy.cs:167), so category default must mean writing an explicit allow for the plugin id. Apply already keeps allow for plugin ids. Test both cases. [medium] Admin-only is not enforced: Locked and Apply use plain CreateDirectory under ProgramData. -- before reading, require policy.json (if present) and the seeded-ids file to be admin-only; set the folder ACL as UpdatesFolderAcl does. Test that an unprotected file seeds nothing. [medium] The seeded-ids file has no corrupt-file or write-order rule. -- write the policy first, then the ids, both under one policy lock with the existing-entry check inside it; a corrupt ids file seeds nothing, otherwise removed entries come back. [medium] The corrupt-file test would pass with PolicyWriter.Read, because Apply refuses bad JSON anyway. -- also assert no id was recorded and seeding happens once the file is fixed. [medium] The existing-entry test can pass wrongly if the code takes the stricter of entry and category. -- test existing allow with category deny (stays allow), and existing deny with category allow. [medium] Missing tests: two plugins replacing one category; absent category; no policy file; user or dev manifest with Replaces seeds nothing; built-in without Replaces seeds nothing; old category entry and unrelated entries unchanged; seeding finishes before MCP.Http launches; corrupt seeded-ids file; lock held by another writer; an invalid manifest is not recorded and is seeded once fixed. [low] The unit has both Depends: none and Depends: 1. -- keep 1. QUESTION: May several built-ins replace the same core category (Container and WSL both replacing containers-wsl)? Recommended: allow it.
Depends: none

Depends: 1

User decision: a moved helper keeps the category's mode. MCP.Http cannot write the admin-only policy file, so the LocalSystem Host does the copy before it starts MCP.Http.

- [ ] Failing test: a policy with containers-wsl deny gives both new plugin ids deny.
- [ ] Read built-in manifests only; copy the replaced category's mode once, never looser, never over an existing entry; absent category gives the category default.
- [ ] Persist seeded ids in an admin-only file, so a removed entry is not seeded again.
- [ ] On a corrupt or unreadable policy seed nothing (do not use PolicyWriter.Read, which returns empty); take the policy lock.
- [ ] Keep the old category readable; never delete its entry. Only built-ins may name one.
- [ ] Done: tests for deny, request, allow, existing entry, remove then restart, corrupt file; lite gate.

### Unit 11: BuiltIn plugin repo and packaging (repos: AiDevHelpers.Plugins.BuiltIn, McpBridge)
Status: pending
Depends: 9

Depends: 9

One repo, a folder per helper. Creating the public repo is hard to undo: ask the user first, naming repo and licence.

- [ ] After the yes: create it (default branch wip), add submodule external/Plugins.BuiltIn, add it to the plugin gate and CI checkout.
- [ ] One placeholder plugin, in Debug packages only, removed when B adds a real one.
- [ ] Failing test: the package holds Plugins\<name>\ and passes PluginVerifier.
- [ ] build-package.ps1 packs Abstractions from external/Plugins and builds the built-ins from the pinned commit.
- [ ] Done: package check passes; lite gate.

### Unit 12: Installer ships and cleans built-ins (repo: McpBridge)
Status: pending
Depends: 10, 11

Depends: 10, 11

The staged updater already mirrors files and rolls back, and HostPluginTrust refuses user-writable or linked folders. service-install.ps1 copies over the old folder, so a removed built-in would stay and still load. After an apply the old Host code is still running, so it cannot seed for the new files.

- [ ] Failing test: after reinstall a removed built-in is gone.
- [ ] Clear $target\Plugins before copying; re-pin the script hash.
- [ ] After an update apply, do not start MCP.Http until the Host has restarted on the new files; seed (unit 10) then.
- [ ] Tests: seeding happens before MCP.Http starts after an update; rollback restores the set and leaves seeded entries harmless; user plugins untouched.
- [ ] Done: installer tests; lite gate.

### Unit 13: Verification on the installed server
Status: pending
Depends: 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12

Depends: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12

Uses a test-only fixture plugin for long, elevation and model calls, installed under Program Files and removed afterwards. It replaces no category, so it needs an elevated enable.

- [ ] Back up policy.json and store.json; list the steps the person does (UAC, tray approvals, plugins enable and remove for the fixture).
- [ ] Install from local wip; run a call over 2 minutes with progress and a cancel through the shim.
- [ ] Elevation approved and declined, a model call, and their audit records.
- [ ] Upgrade with a category set to deny; a built-in removed on reinstall and on update; a rollback; an update during a long call.
- [ ] Restore the machine; record results. Done when all pass or each failure has a unit.
