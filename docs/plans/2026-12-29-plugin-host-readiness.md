# Plugin host readiness: what plans B and later need from the host
State: implementing
Change: Unit review findings and user decisions: diagnostic audit log, any configured model backend with secret scan and audit, updates wait for long calls.
Change: Second review: audit log before elevation and model, release after all Plugins changes, Host to MCP.Http channel, host provider handling in the contract gate, upgrade seeding order.
Change: User decision: each host service (elevation, model access) for a built-in plugin gets its own policy item, so it can be denied or prompted separately from the calling plugin mode. Unit 1 rewritten to fold in the review findings.
Change: Unit 1 done. Folded in its decisions: the host handler test (aidevhelpers.elevation called by a built-in through the gate) moved to unit 7; host-service modes are Allow, Request and Deny; host contract ids come from the one registry (aidevhelpers.elevation, aidevhelpers.model).
Change: Units 5 and 10 reviewed (commits b081162f and d3664e17). Folded in the user's answers: an unlisted satellite refuses the whole plugin; the host ProcessHelpers is shared with all plugins; several built-ins may replace one category. Unit 1 is done and cannot be revised, so its replacement refusals (non-built-in, unknown category, duplicate, server-control) move into unit 10. Defaults named in the units: the ProcessHelpers fixture and tests live in McpBridge; built-ins are pinned to the host commit, checked in unit 11.
Concurrency: f3ca0c5ee344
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

The shim awaits each forward before reading the next line, so during a long call cancel, ping and other calls never arrive, and a late reply is cut off by HttpClient's 100 s default.

- [ ] Failing test: a second call completes while a first is still running.
- [ ] Relay concurrently with serialized stdout; serialize session recovery (SessionId, re-approval, reopen) so two calls hitting a 401 or restart give one prompt and one session.
- [ ] No cut-off for a running call: test with an injectable timeout and a fake server that delays the headers.
- [ ] Tests: notifications/cancelled reaches the server, initialize ordering kept, restart reconnects.
- [ ] Done: shim tests pass; lite gate.

### Unit 3: Per-tool time limits for long calls (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending
Depends: 5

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

User decision: an update waits, up to 30 minutes. McpUpdateDrain calls control.Hold() first, which kills MCP.Http, and the Host cannot see running calls.

- [ ] Failing test: with a long call running, apply does not call Hold until the call ends.
- [ ] Add an authenticated Host to MCP.Http channel: running long calls, refuse new long calls while draining; only the Host account may use it.
- [ ] Wait before Hold(); the tray shows what it is waiting for and can ask the Host to apply now.
- [ ] At the limit apply anyway and record the cut call.
- [ ] Done: tests for no call, finishing call, limit reached, unauthenticated channel use; lite gate.

### Unit 5: Shared process library for plugins (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending
Review: model=sonnet prompt=ab1d400edc47
[high] The stale-copy test says the plugin's own copy is both refused and loaded. -- pick one: refuse it with a named SkipReason and test the refusal (default taken), and make the test match. [high] external/Plugins/scripts/pack-plugin.ps1 is a second packer the unit misses; it copies satellites without manifest entries and has its own hostProvided list without ProcessHelpers. -- change both and add a test. [high] The Plugins repo has no ProcessHelpers, and ManifestTool strips the DLL, so a plugin using it fails in PluginTestHost, plugins validate and the smoke runner. -- say how each host resolves it (default: the host copy is resolved from the McpBridge build; the Plugins-repo tools report a clear reason when it is absent). [high] No SchemaVersion is set for the satellite element; older hosts reject the unknown element. -- require schema 4 when satellites exist (error code under 3), state that ManifestTool sets SchemaVersion=4 then, and test both. [medium] Satellite validation is unspecified. -- culture uses a strict pattern (no separators, dots or ..); File ends .resources.dll; normal entries must not; (culture, file) duplicates refused case-insensitively; drop the PluginVerifier.cs:65 exclusion and compare culture\file paths. Test traversal, duplicate, two cultures with one file name, a satellite nested deeper or at the root. [medium] A plugin built against a newer ProcessHelpers than the host's fails at bind time with an unclear error. -- check the referenced version at load and report a named reason; test it. [medium] The timeout test is not failing-first (CommandRunner already does this) and mixes timeout and cancel. -- label it a characterization test; assert TimedOut for timeout and OperationCanceledException for cancel separately; cancel through the tool call's token; grandchild reports its PID; bounded waits; clean up leftovers. [medium] Missing tests: user-origin and dev-origin plugins get the host ProcessHelpers; a ProgressContext.Current heartbeat from a plugin command reaches the host sink; ManifestTool excludes ProcessHelpers.dll; an old-schema plugin with satellites gets the expected skip reason. [medium] de-DE falls back to de and translated-differs-from-neutral can pass for the wrong reason. -- assert the satellite's load context is the plugin's; set and restore CurrentUICulture; the unload test loads a satellite first. [low] The unit names PluginActivator.Load, but the Abstractions check is in the nested PluginLoadContext.Load (PluginActivator.cs:547-563). -- fix the reference; update the PluginVerifier doc comment ("Satellite ... ignored"). QUESTION: Should third-party plugin authors be able to use ProcessHelpers with the Plugins repo's own tools (test host, plugins validate) with no package release, or is it McpBridge-hosted only for now?
Depends: none

Depends: none

Decisions: the host ProcessHelpers is shared with all plugins, user and dev included (user answer). An unlisted satellite refuses the whole plugin (user answer). The fixture and its tests live in McpBridge, since the Plugins repo has no ProcessHelpers submodule. No package release; the ProcessHelpers repo itself is not changed. ProgressContext.Current is shared too, so plugin heartbeats reach the host sink; coordinate with unit 3.

- [ ] Schema: a satellite element (culture, file, hash) in plugin.xsd, the reader, the model, PublicAPI, ManifestTool and PluginVerifier. Satellite file names keep the no-separator rule otherwise.
- [ ] Load context resolves satellites by (culture, name) from verified bytes, before the shared and family rules; keys do not collide across cultures.
- [ ] Name AiDevHelpers.ProcessHelpers in the shared list next to the unconditional Abstractions check in PluginActivator.Load; reserve the name so a plugin's own copy is refused; exclude it from the staged output in ManifestTool (IsHostProvided).
- [ ] Failing test: a stale copy listed in the manifest with its hash, observably different; a tool calls a CommandRunner member; the load context is Default and is the host's instance.
- [ ] Failing test: a fixture referencing ProcessHelpers is staged by ManifestTool; the DLL is neither in the folder nor in plugin.xml, and the plugin still loads and runs.
- [ ] Satellite tests: translated value differs from neutral; de-DE falls back to de; an unlisted satellite refuses the plugin; a wrong hash and a missing file each refuse it; ManifestTool round trip; the context unloads. Replace SatelliteResourceAssembliesAreNotLoadedSoNotRefused in PluginVerifierTests.cs.
- [ ] Timeout test: a grandchild and its parent are both recorded and both exit; cancelling the call kills the tree; the output cap sets StdOutTruncated. The fixture passes the call's CancellationToken.
- [ ] Done: tests pass; lite gate on Plugins and McpBridge.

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

The broker, pins and approvals stay in the host. Not a security boundary (in-process code can start programs), so built-ins only. Its own policy item (unit 1). Contract id aidevhelpers.elevation from the unit 1 registry. Modes: Allow runs, Request prompts on each call, Deny refuses.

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

wsl do needs a model. User decision: any configured backend, with a secret scan and an audit record. Its own policy item (unit 1). Contract id aidevhelpers.model from the unit 1 registry. Modes: Allow runs, Request prompts on each call, Deny refuses.

- [ ] Failing test: a fixture plugin gets a completion for a system and a user text from a fake server.
- [ ] Text in and out only, size cap, cancellation, host timeout and per-plugin concurrency limit; the host picks backend and model; no endpoint or key reaches the plugin.
- [ ] Requires the manifest capability; prompts holding a detected secret are refused with a code; the audit record names the plugin and whether the backend is remote.
- [ ] Distinct codes for unreachable and no model.
- [ ] Done: tests for each refusal; lite gate.

### Unit 9: Release the Plugins packages (repo: AiDevHelpers.Plugins)
Status: pending
Depends: 3, 5, 7, 8

Depends: 1, 3, 5, 7, 8

Adds public API to that repo (units 3, 5, 7 and 8).

- [ ] Public API baseline updated and the compatibility tests pass.
- [ ] One release; merging to main only with the user's approval.
- [ ] Done: the packages are published and McpBridge pins that commit.

### Unit 10: Carry category policy over to plugin ids (repo: McpBridge)
Status: pending
Review: model=sonnet prompt=e7273470b6a9
[high] Replaces cannot name a core category: plugin.xsd types it PluginId (needs a dot), so containers-wsl is invalid. -- add the AiDevHelpers.Plugins schema and reader change, with a test that Replaces="containers-wsl" is valid; unit 9's release depends on it. [high] Seeding rewrites policy through PolicyWriter.ReadInto, which turns null into allow and throws on bool, object, array or a non-object root. -- strict read: any non-string value or bad shape seeds nothing; test unrelated null, bool, object and unknown-string entries are not loosened. [high] An unreadable or locked policy.json must not count as absent (PolicyWriter.Read returns empty on IO error). -- seed nothing on any IO or access error; only a confirmed-missing file is absent; test with the file held open exclusively. [medium] "Refused" is ambiguous. -- say where each refusal is enforced (loader, test host, list command) and assert the skip reason in each. [medium] "Repeated key in one manifest" cannot happen in one XML attribute. -- drop it. [medium] The Host does not reference MCP.Core, where IsAdminOnlyFile and IsProtected live. -- name the shared project; seed only from built-in root manifests that pass IsProtected; test an unprotected or junctioned built-in folder. [medium] The UpdatesFolderAcl pattern follows junctions and leaves a non-admin owner. -- refuse reparse points on the policy folder and its parents; require admin or SYSTEM owner; order: check, set ACL, check files, read; test junctioned and user-owned folders. [medium] "Finishes before MCP.Http launches" needs a hosted service, not a BackgroundService. -- do the work in IHostedService.StartAsync; test registration order and that the supervisor starts after a seeding failure too. [medium] Locked and Apply are private; SetPlugin cannot set only if absent. -- add a PolicyWriter method that reads, checks, writes policy and seeded ids (temp file and rename) under one lock; test an entry written under the lock survives. [medium] Recording every built-in's id blocks a later Replaces from being seeded. -- record only ids whose valid Replaces was processed; test adding Replaces in an upgrade. [medium] Missing tests: second run does not re-add a removed entry; user-changed mode survives restart; crash between the two writes converges; non-admin-only files seed nothing; category request and allow both carry over; missing categories property. [medium] Seeds-nothing and never-loosened tests pass with a seeder that does nothing. -- add a positive control in each run. [low] A corrupt seeded-ids file blocks seeding forever with no visible cause. -- log a warning with the path and recovery step. [low] A seeded allow stays after a built-in is removed. -- accept and document it (default). QUESTION: none.
Depends: none

Depends: 1

Unit 1 is done, so its replacement refusals are implemented here. Several built-ins may replace one category (user answer), each seeded with the category's mode. MCP.Http cannot write the admin-only policy file, so the LocalSystem Host does the copy before it starts MCP.Http.

- [ ] Replacement checks (unit 1 gap): Replaces from a user or dev manifest seeds nothing; an unknown or non-core category is refused; server-control is never seeded; a repeated key in one manifest is refused. Tests for each.
- [ ] Failing test: a policy with containers-wsl deny gives both Container and WSL plugin ids deny.
- [ ] Strict read of policy.json: a non-object root, a non-object categories, or a numeric value seeds nothing; a null or unknown mode becomes request. Test each shape.
- [ ] Absent category or no policy.json: write an explicit allow for the plugin id, because ToolPolicy denies an absent entry. Test both.
- [ ] Existing entries are never loosened or tightened: existing allow with category deny stays allow; existing deny with category allow stays deny.
- [ ] Admin-only: policy.json (if present) and the seeded-ids file must be admin-only before they are read; set the folder ACL as UpdatesFolderAcl does. An unprotected file seeds nothing.
- [ ] Write order: policy first, then the seeded ids, both under one policy lock with the existing-entry check inside it. A corrupt seeded-ids file seeds nothing.
- [ ] Seeding is a hosted service between StartupUpdateService and McpSupervisor: it catches, logs and returns; on failure no ids are recorded; it finishes before MCP.Http launches.
- [ ] Tests: two plugins replacing one category; absent category; no policy file; user or dev manifest with Replaces seeds nothing; built-in without Replaces seeds nothing; old category entry and unrelated entries unchanged; corrupt seeded-ids file; lock held by another writer; an invalid manifest is not recorded and is seeded once fixed after a corrupt policy is repaired.
- [ ] Done: tests pass; lite gate.

### Unit 11: BuiltIn plugin repo and packaging (repos: AiDevHelpers.Plugins.BuiltIn, McpBridge)
Status: pending
Depends: 9

Depends: 9

One repo, a folder per helper. Creating the public repo is hard to undo: ask the user first, naming repo and licence.

- [ ] After the yes: create it (default branch wip), add submodule external/Plugins.BuiltIn, add it to the plugin gate and CI checkout.
- [ ] One placeholder plugin, in Debug packages only, removed when B adds a real one.
- [ ] Failing test: the package holds Plugins\<name>\ and passes PluginVerifier.
- [ ] build-package.ps1 packs Abstractions from external/Plugins and builds the built-ins from the pinned commit.
- [ ] Check that built-ins are pinned to the same commit as the host, so no built-in builds against a newer API than the host copy.
- [ ] Done: package check passes; lite gate.

### Unit 12: Installer ships and cleans built-ins (repo: McpBridge)
Status: pending
Depends: 4, 10, 11

Depends: 10, 11

The staged updater already mirrors files and rolls back, and HostPluginTrust refuses user-writable or linked folders. service-install.ps1 copies over the old folder, so a removed built-in would stay and still load. After an apply the old Host code is still running, so it cannot seed for the new files.

- [ ] Failing test: after reinstall a removed built-in is gone.
- [ ] Clear $target\Plugins before copying; re-pin the script hash.
- [ ] After an update apply, do not start MCP.Http until the Host has restarted on the new files; seed (unit 10) then.
- [ ] Tests: seeding happens before MCP.Http starts after an update; rollback restores the set and leaves seeded entries harmless; user plugins untouched.
- [ ] Done: installer tests; lite gate.

### Unit 13: Verification on the installed server
Status: pending
Depends: 3, 4, 5, 6, 7, 8, 9, 10, 11, 12

Depends: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12

Uses a test-only fixture plugin for long, elevation and model calls, installed under Program Files and removed afterwards. It replaces no category, so it needs an elevated enable.

- [ ] Back up policy.json and store.json; list the steps the person does (UAC, tray approvals, plugins enable and remove for the fixture).
- [ ] Install from local wip; run a call over 2 minutes with progress and a cancel through the shim.
- [ ] Elevation approved and declined, a model call, and their audit records.
- [ ] Upgrade with a category set to deny; a built-in removed on reinstall and on update; a rollback; an update during a long call.
- [ ] Restore the machine; record results. Done when all pass or each failure has a unit.
