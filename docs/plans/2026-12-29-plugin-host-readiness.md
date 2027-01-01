# Plugin host readiness: what plans B and later need from the host
State: implementing
Change: Unit review findings and user decisions: diagnostic audit log, any configured model backend with secret scan and audit, updates wait for long calls.
Change: Second review: audit log before elevation and model, release after all Plugins changes, Host to MCP.Http channel, host provider handling in the contract gate, upgrade seeding order.
Change: User decision: each host service (elevation, model access) for a built-in plugin gets its own policy item, so it can be denied or prompted separately from the calling plugin mode. Unit 1 rewritten to fold in the review findings.
Change: Unit 1 done. Folded in its decisions: the host handler test (aidevhelpers.elevation called by a built-in through the gate) moved to unit 7; host-service modes are Allow, Request and Deny; host contract ids come from the one registry (aidevhelpers.elevation, aidevhelpers.model).
Change: Units 5 and 10 reviewed (commits b081162f and d3664e17). Folded in the user's answers: an unlisted satellite refuses the whole plugin; the host ProcessHelpers is shared with all plugins; several built-ins may replace one category. Unit 1 is done and cannot be revised, so its replacement refusals (non-built-in, unknown category, duplicate, server-control) move into unit 10. Defaults named in the units: the ProcessHelpers fixture and tests live in McpBridge; built-ins are pinned to the host commit, checked in unit 11.
Change: Unit 5 and unit 10 reviews recorded (commits 2a8d9bc0 and the unit 10 review). Folded in: the user chose "Resolve in Plugins tools too" for ProcessHelpers, and refusal for a plugin's own copy. Units 9 and 3 and 12 dependencies updated from the unit 0 review and the Replaces schema gap. Units 1 and 2 are done and kept.
Change: Unit 5 and unit 10 reviews recorded (5bf06235, 6b831d63). User answers: ProcessHelpers version is accepted at major.minor; ProcessHelpers is published as a package so packed Loader and Testing can depend on it. Units 5 and 10 rewritten with the findings; unit 9 gains the ProcessHelpers publish. Units 1 and 2 kept.
Rechecks: plan=1 implementation=0 reset=0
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

Depends: 1, 2, 5

Plugin calls stop at 2 minutes and three timeouts block the plugin; container exec and wsl run allow 600 s, builds and gates run longer. The SDK already binds progress and CancellationToken; add no new interface unless a test shows they fail. Depends on unit 5 because both touch ProgressContext.Current.

- [ ] Failing test: a tool declaring a longer limit runs past 2 minutes (fake clock) and completes.
- [ ] Manifest and attribute limit, capped at 30 minutes; undeclared tools keep 2 minutes.
- [ ] Long calls may hold at most 3 of the 4 slots; the next is refused with a code; test a timed-out call that ignores cancellation.
- [ ] Tests for progress, client cancel not counted toward the block, over cap, result size cap.
- [ ] Done: tests pass; lite gate.

### Unit 4: Updates wait for long calls (repo: McpBridge)
Status: pending

Depends: 3

User decision: an update waits, up to 30 minutes. McpUpdateDrain calls control.Hold() first, which kills MCP.Http, and the Host cannot see running calls.

- [ ] Failing test: with a long call running, apply does not call Hold until the call ends.
- [ ] Add an authenticated Host to MCP.Http channel: running long calls, refuse new long calls while draining; only the Host account may use it.
- [ ] Wait before Hold(); the tray shows what it is waiting for and can ask the Host to apply now.
- [ ] At the limit apply anyway and record the cut call.
- [ ] Done: tests for no call, finishing call, limit reached, unauthenticated channel use; lite gate.

### Unit 5: Shared process library for plugins (repos: AiDevHelpers.ProcessHelpers, AiDevHelpers.Plugins, McpBridge)
Status: pending
Review: model=sonnet prompt=257a56b9c2a1
[high] ProcessHelpers publishes only to GitHub Packages, which needs a token; Plugins' nuget.config allows only nuget.org, so Plugins cannot restore it. -- decide the feed (question); add nuget.config, CI auth and author setup steps; check check-release-assets.ps1 if bundled. [high] Ordering is circular: unit 5 needs the package, but its publish is in unit 9, which depends on 5. -- make the publish the first step of unit 5; name the version (NBGV, version.json 1.0-alpha) and the approval. [high] Built-ins "build against the pinned package" conflicts with the host using a ProjectReference; the root nuget.config maps AiDevHelpers.* to F:\LocalNuget. -- state how McpBridge resolves one ProcessHelpers; add a source mapping; test that built-in, host and Loader see one version. [high] The metadata name check reads every listed DLL; PluginVerifier.Verify promises never to throw, and existing tests use fake bytes. -- define the result for a non-PE or native file; catch BadImageFormatException; test it and cover the fake-byte fixtures. [high] The "reserve the name for contracts" test is vacuous: contract Id is a lowercase PluginId and already refused. -- drop it, or test a contract whose assembly metadata name is ProcessHelpers under another id; do not add it to HostContracts.IsReserved. [medium] The heartbeat test passes even if CommandRunner never reaches the sink (ProgressPulse beats on its own timer). -- make the interval injectable; assert the note reflects the plugin command's activity. [medium] Default-context and user/dev-origin tests pass today with no shared-list change; the shared-list edit is unreachable once copies are refused. -- mark these characterization; drop the edit or test it with a VerifiedPlugin that bypasses the verifier. [medium] pack-plugin.ps1 copies a listed ProcessHelpers from a hand-written plugin.xml. -- fail pack-plugin and ManifestTool on a listed copy; test it. [medium] The version test cannot use a real newer package (assembly version stays 1.0.0.0). -- compile fixtures against stub assemblies versioned 1.1 and 0.9; test a newer reference in a contract or IDE assembly too. [medium] Satellite metadata culture and name are not checked against (culture, file). -- refuse a mismatch; test it, plus traversal or absolute File, hash mismatch, missing file, and an unlisted satellite beside a listed one. [medium] De-DE fallback and culture-restored tests pass on normal .NET behaviour. -- keep them only with a translated-value assert; the unload test asserts the satellite loaded first. [medium] The validate, smoke and test-host tests may pass without change once the projects reference ProcessHelpers; PluginTestHost never runs the verifier. -- run them from the packed tools on a clean feed so a missing dependency fails. [low] Refusing unlisted satellites breaks staged schema 3 plugins that carry them. -- note that a rebuild is needed; CHANGELOG entry. [low] New SkipReason values: append at the end, map to PLG 200+value; name the ci.yml and release-package.yml checkouts. QUESTION: Which feed should AiDevHelpers.ProcessHelpers be published to? (nuget.org, GitHub Packages, or a nupkg in the Plugins release assets) QUESTION: Approve the merge to ProcessHelpers main that unit 5 needs, and is the package stable or a prerelease?

Depends: none

Decisions (user answers): the host ProcessHelpers is shared with all plugins, user and dev included. An unlisted satellite refuses the whole plugin. Resolution also works in the Plugins repo's own tools (test host, plugins validate, smoke runner). ProcessHelpers is published as a package; the packed Loader and Testing packages depend on it. Version detection is major.minor only (accepted): additive members are not detected and fail at call time. ProgressContext.Current is shared, so plugin heartbeats reach the host sink; coordinate with unit 3.

ProcessHelpers publish: the ProcessHelpers repo's release workflow publishes AiDevHelpers.ProcessHelpers at one version; Plugins adds it to Directory.Packages.props with central package management. No submodule is added to Plugins. Built-ins in McpBridge build against the pinned package version too.

- [ ] Failing test: a plugin shipping its own ProcessHelpers copy is refused with a named SkipReason (new code), and the refusal is asserted in the loader.
- [ ] Valid plugin without a copy: calls CommandRunner; the load context is Default and is the host's instance; characterization (already passes when the host references the assembly).
- [ ] Stale copy listed in the manifest with its hash, observably different, refused with the same code.
- [ ] Name check: refuse any listed assembly whose metadata assembly name is AiDevHelpers.ProcessHelpers, case-insensitively, not only by file name; test a renamed DLL and a case-variant copy.
- [ ] Reserve the name for contracts: a Provides contract named AiDevHelpers.ProcessHelpers is refused; test it.
- [ ] Name AiDevHelpers.ProcessHelpers in the shared list next to the unconditional Abstractions check in PluginLoadContext.Load (PluginActivator.cs:547-563). ManifestTool (IsHostProvided) and scripts/pack-plugin.ps1 exclude the DLL from the staged output.
- [ ] Failing test: ManifestTool and pack-plugin.ps1 each stage a fixture referencing ProcessHelpers; the DLL is neither in the folder nor in plugin.xml, and the plugin loads and runs.
- [ ] Failing test: plugins validate, plugins dev smoke and PluginTestHost each run a plugin that calls ProcessHelpers and ships no copy; each passes.
- [ ] Version: read references from every verified assembly's bytes (not only loaded ones); a reference newer than the host's major.minor is refused at load with a named reason; test a newer reference in a Library, plus equal and older controls.
- [ ] Progress: wrap plugin tool calls in PluginHosting with ProgressReporter.RunAsync; failing test through that path with a progress token gives a heartbeat at the host sink.
- [ ] Schema 4: satellite element (culture, file, hash) in plugin.xsd, reader, model, PublicAPI, ManifestTool and PluginVerifier. Under schema 3 a satellite is refused with its own code. ManifestTool writes the satellite entries, hashes and SchemaVersion 4 when satellites exist; pack-plugin.ps1 validates hand-written entries against the same rules (refuses unlisted satellites or schema 3); test its output through PluginVerifier.
- [ ] Satellite validation: culture is a strict pattern (no separators, dots or ..); File ends .resources.dll; a normal entry (Common, Core, Library) ending .resources.dll is refused; a Satellite File not ending in it is refused; (culture, file) duplicates are refused case-insensitively. Drop the exclusion at PluginVerifier.cs:65 and compare culture\file paths. Each with a valid control.
- [ ] Load context resolves satellites by (culture, name) from verified bytes, before the shared and family rules; keys do not collide across cultures.
- [ ] Satellite behaviour: translated value differs from neutral; de-DE falls back to de; the satellite's load context is the plugin's; CurrentUICulture set and restored; the unload test loads a satellite first. Replace SatelliteResourceAssembliesAreNotLoadedSoNotRefused (PluginVerifierTests.cs:116).
- [ ] Characterization (not failing-first): timeout gives TimedOut; cancel through the tool call's token gives OperationCanceledException; grandchild PID reported and both exit; output cap sets StdOutTruncated.
- [ ] Missing tests: user-origin and dev-origin plugins get the host copy; old-schema plugin with satellites gets the expected skip reason.
- [ ] Nested checkout note: recursive init is not needed now (package, not submodule); confirm ci.yml and release.yml restore packages only.
- [ ] Done: tests pass; lite gate on Plugins and McpBridge.

### Unit 6: Per-call audit log, diagnostic (repo: McpBridge)
Status: pending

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

Depends: 1, 6, 7

wsl do needs a model. User decision: any configured backend, with a secret scan and an audit record. Its own policy item (unit 1). Contract id aidevhelpers.model from the unit 1 registry. Modes: Allow runs, Request prompts on each call, Deny refuses.

- [ ] Failing test: a fixture plugin gets a completion for a system and a user text from a fake server.
- [ ] Text in and out only, size cap, cancellation, host timeout and per-plugin concurrency limit; the host picks backend and model; no endpoint or key reaches the plugin.
- [ ] Requires the manifest capability; prompts holding a detected secret are refused with a code; the audit record names the plugin and whether the backend is remote.
- [ ] Distinct codes for unreachable and no model.
- [ ] Done: tests for each refusal; lite gate.

### Unit 9: Release the Plugins packages (repo: AiDevHelpers.Plugins)
Status: pending

Depends: 1, 3, 5, 7, 8, 10

Adds public API to that repo (units 3, 5, 7, 8), the Replaces core-category schema type and the new SkipReason values from units 5 and 10, and the ProcessHelpers package dependency from unit 5.

- [ ] Public API baseline updated and the compatibility tests pass.
- [ ] One release; merging to main only with the user's approval.
- [ ] Done: the packages are published and McpBridge pins that commit.

### Unit 10: Carry category policy over to plugin ids (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending
Review: model=sonnet prompt=88f150e04e91
[high] PluginTestHost never calls PluginDiscovery; StartCoreAsync reads the manifest and only runs HostRefusal. -- put the Replaces origin check in a function shared by both; test through StartInHostAsync with User and Dev sources and a built-in control. [high] The enum "(containers-wsl)" contradicts the parity test against ToolCatalog.Categories minus server-control (20 values). -- state the enum's full content; the parity test lives in McpBridge. [high] plugin.xsd:274 types Replaces as PluginId, and ManifestSchema4Tests accepts acme.containers. -- list both changes; test that a plugin id and server-control are InvalidManifest. [high] Owner and junction tests pass with the checks missing (tests run non-elevated). -- inject owner, reparse and ACL predicates; for each negative (folder owner, policy.json owner, ids-file owner, junctioned parent, unprotected built-in root) flip only that one from an all-pass control that seeds. [medium] PolicyWriter.ReadInto uses GetString: a preserved number or object makes a later tray write or plugins list throw, and null is rewritten as allow. -- read strictly there too; test a tray write after seeding. [medium] The lock test passes with no lock. -- from the hook, start PolicyWriter.SetPlugin on another thread; assert it does not finish while the seeder holds the lock; both entries present afterwards. [medium] Parents of the policy folder are checked only for reparse points; mcp-http (Program.cs:221) can be created by the user. -- require admin or SYSTEM owner and ACL on mcp-http and AiDevHelpers too, set by the Host or installer. [medium] Hosted-service order cannot be asserted because registration is inline in Program.cs. -- extract a registration method and assert the IHostedService order. [medium] A missing policy folder on a fresh install is unspecified. -- create it, apply the ACL, then check; test with no folder. [low] The update-skip sentence has no signal or test here. -- move it to unit 12 or define a flag and test it. [low] The non-string category value rule does not say whether it skips the run or that category's plugins. -- state it; test a second valid category. [low] A built-in failing the PluginId regex is silent. -- log a warning and assert it. [low] Cancellation propagating out of StartAsync is untested. -- add the test. [low] The invalid-manifest test mixes two cases. -- split it. QUESTION: Which core categories may a built-in replace: all 20 except server-control, or only containers-wsl for now?

Depends: 1

Unit 1 is done, so its replacement refusals and the Replaces schema type are implemented here. Replaces is a core-category XSD enum (containers-wsl); an invalid value is InvalidManifest with a PLG code. The refusal for a non-built-in manifest is in PluginDiscovery (AiDevHelpers.Plugins), so the loader, the test host, the list command and the seeder share it; new SkipReason values are named in the Plugins repo with the public API baseline. Several built-ins may replace one category (user answer), each seeded with the category's mode. The LocalSystem Host does the copy before MCP.Http starts; MCP.Http cannot write the admin-only policy file.

Refusals: non-built-in Replaces is skipped with its SkipReason in each consumer (test with a valid core value, containers-wsl, and a built-in control). A bad value is InvalidManifest. A parity test compares the schema enum with ToolCatalog.Categories minus server-control.

Seeding: a new PolicyWriter method edits policy.json with JsonNode, preserving every other property and value, and writes the policy and the seeded ids (temp file and rename) under one lock. It runs in IHostedService.StartAsync between StartupUpdateService and McpSupervisor. It records only ids whose valid Replaces was processed (including when an entry already existed). It reads built-in manifests from the built-in root only and requires IsProtected. IsAdminOnlyFile and IsProtected move to a shared project named at implementation, since the Host does not reference MCP.Core. Any exception except cancellation is caught and logged with the path and recovery step; seeding never fails Host start. After an update apply, the seeder skips; that is handled by unit 12 explicitly.

Security: the policy folder and its parents are checked for reparse points before the lock is taken; the policy folder and its policy.json and seeded-ids file require an admin or SYSTEM owner; then the folder ACL is set as UpdatesFolderAcl does; then files are checked; then the lock is taken and the files read. A warning with path and recovery step is logged on every refusal. Any IO or access error seeds nothing; only a confirmed-missing file counts as absent.

Strict read, by value kind: for the replaced category's value, null or an unknown string reads as request; any other non-string value (number, bool, object, array) seeds nothing. For unrelated entries, every value is preserved unchanged. A non-object root, non-object categories or a missing categories property seeds nothing. Existing entries are never loosened or tightened. An absent category, or no policy file, writes an explicit allow for the plugin id, because ToolPolicy denies an absent entry. A built-in id that fails the PluginId regex is skipped. A corrupt seeded-ids file seeds nothing and logs a warning.

- [ ] Failing test: Replaces="containers-wsl" reads valid in schema 4; a non-built-in manifest with it is skipped with its SkipReason in the loader, test host and list command; a built-in control is seeded.
- [ ] Failing test: a bad Replaces value is InvalidManifest with a PLG code; parity test against ToolCatalog.Categories minus server-control.
- [ ] Failing test: a policy with containers-wsl deny gives Container and WSL plugin ids deny; a valid built-in is seeded in the same run (positive control).
- [ ] Round trip: the seeded file parses with ToolPolicy.TryParse; Decide on a plugin tool returns Allow, Refuse and Ask for allow, deny and request.
- [ ] Strict read: for each JSON kind (null, bool, number, object, array, unknown string) in the category value and in unrelated entries, with the expected result; non-object root; non-object categories; missing categories property; an unrelated top-level property survives.
- [ ] Absent category or no policy file: explicit allow written for the plugin id; both tested.
- [ ] Existing entries: allow with category deny stays allow; deny with category allow stays deny; category request and allow both carry over.
- [ ] Unreadable or locked policy.json (held open exclusively) seeds nothing; access denied counts as an error, not absent.
- [ ] Owner and reparse: a junctioned policy folder or parent seeds nothing; a non-admin-owned policy folder seeds nothing; a user-owned policy.json or seeded-ids file seeds nothing; a junctioned built-in folder seeds nothing.
- [ ] Composition: default construction uses the real IsProtected and IsAdminOnlyFile; a test asserts the folder ACL is applied; the hosted-service registration order is asserted in the built host.
- [ ] Write order: a crash between the policy write and the ids write converges on next start; a corrupt seeded-ids file seeds nothing and logs the warning.
- [ ] Lock: a test hook between taking the lock and reading proves an entry written under the lock survives.
- [ ] Second run does not re-add a removed entry; a user-changed mode survives restart; an upgrade that adds Replaces is seeded.
- [ ] Two plugins replacing one category are both seeded; a built-in without Replaces seeds nothing and records no id; a user or dev root manifest with a valid Replaces seeds nothing and records no id.
- [ ] Any exception during seeding (InvalidOperationException, TimeoutException, IOException after the lock retry) does not escape StartAsync; the supervisor still starts.
- [ ] An invalid manifest is not recorded and is seeded once fixed after a corrupt policy is repaired.
- [ ] Done: tests pass; lite gate on Plugins and McpBridge.

### Unit 11: BuiltIn plugin repo and packaging (repos: AiDevHelpers.Plugins.BuiltIn, McpBridge)
Status: pending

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

The staged updater already mirrors files and rolls back, and HostPluginTrust refuses user-writable or linked folders. service-install.ps1 copies over the old folder, so a removed built-in would stay and still load. After an apply the old Host code is still running, so it cannot seed for the new files.

- [ ] Failing test: after reinstall a removed built-in is gone.
- [ ] Clear $target\Plugins before copying; re-pin the script hash.
- [ ] After an update apply, do not start MCP.Http until the Host has restarted on the new files; seed (unit 10) then; the seeder skips the run that applied the update.
- [ ] Tests: seeding happens before MCP.Http starts after an update; rollback restores the set and leaves seeded entries harmless; user plugins untouched.
- [ ] Done: installer tests; lite gate.

### Unit 13: Verification on the installed server
Status: pending

Depends: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12

Uses a test-only fixture plugin for long, elevation and model calls, installed under Program Files and removed afterwards. It replaces no category, so it needs an elevated enable.

- [ ] Back up policy.json and store.json; list the steps the person does (UAC, tray approvals, plugins enable and remove for the fixture).
- [ ] Install from local wip; run a call over 2 minutes with progress and a cancel through the shim.
- [ ] Elevation approved and declined, a model call, and their audit records.
- [ ] Upgrade with a category set to deny; a built-in removed on reinstall and on update; a rollback; an update during a long call.
- [ ] Restore the machine; record results. Done when all pass or each failure has a unit.
