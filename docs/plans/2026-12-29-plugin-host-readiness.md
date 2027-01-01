# Plugin host readiness: what plans B and later need from the host
State: implementing
Change: Unit review findings and user decisions: diagnostic audit log, any configured model backend with secret scan and audit, updates wait for long calls.
Change: Second review: audit log before elevation and model, release after all Plugins changes, Host to MCP.Http channel, host provider handling in the contract gate, upgrade seeding order.
Change: User decision: each host service (elevation, model access) for a built-in plugin gets its own policy item, so it can be denied or prompted separately from the calling plugin mode. Unit 1 rewritten to fold in the review findings.
Change: Unit 1 done. Folded in its decisions: the host handler test (aidevhelpers.elevation called by a built-in through the gate) moved to unit 7; host-service modes are Allow, Request and Deny; host contract ids come from the one registry (aidevhelpers.elevation, aidevhelpers.model).
Change: Units 5 and 10 reviewed (commits b081162f and d3664e17). Folded in the user's answers: an unlisted satellite refuses the whole plugin; the host ProcessHelpers is shared with all plugins; several built-ins may replace one category. Unit 1 is done and cannot be revised, so its replacement refusals (non-built-in, unknown category, duplicate, server-control) move into unit 10. Defaults named in the units: the ProcessHelpers fixture and tests live in McpBridge; built-ins are pinned to the host commit, checked in unit 11.
Change: Unit 5 and unit 10 reviews recorded (commits 2a8d9bc0 and the unit 10 review). Folded in: the user chose "Resolve in Plugins tools too" for ProcessHelpers, and refusal for a plugin's own copy. Units 9 and 3 and 12 dependencies updated from the unit 0 review and the Replaces schema gap. Units 1 and 2 are done and kept.
Change: Unit 5 and unit 10 reviews recorded (5bf06235, 6b831d63). User answers: ProcessHelpers version is accepted at major.minor; ProcessHelpers is published as a package so packed Loader and Testing can depend on it. Units 5 and 10 rewritten with the findings; unit 9 gains the ProcessHelpers publish. Units 1 and 2 kept.
Change: Unit 5 and unit 10 reviews recorded (a049aec6, a4aa03a7). User answers: ProcessHelpers publishes to GitHub Packages as a prerelease (merge to ProcessHelpers main approved); a built-in may replace all 20 core categories except server-control. Publish is the first step of unit 5, not unit 9. Units 1 and 2 kept.
Change: Unit 5 and unit 10 reviews recorded (2b914713, 753b4289). User answers: a replacing plugin whose policy cannot be seeded is blocked entirely, contract calls included; the Host or installer takes ownership of %ProgramData%\AiDevHelpers; ProcessHelpers is public, so outside authors restore it with a token (user sets package visibility on GitHub). Step 1 of unit 5 is dropped: the publish already ran on main.
Change: Unit 5 and unit 10 reviews recorded (4326f24e, 1e701dc3). User answers: ProcessHelpers nupkg also ships in the Plugins release assets so authors restore without a token; a replaced category is a ceiling on its replacing plugins, checked at every start. Unit 5's plugins validate proof now uses plugins dev with a smoke call. Unit 12's premise corrected: service-install.ps1 already clears $target\Plugins. Units 1 and 2 kept.
Rechecks: plan=4 implementation=0 reset=0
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
Review: model=sonnet prompt=655c58c73d8c
[high] The root NuGet.config and nuget.ci.config mapping is wrong: nuget.ci.config has no packageSourceMapping, so a single mapping breaks restore for every other package; the root has no GitHub source. McpBridge never needs the package (Common has an unconditional ProjectReference to the submodule). -- drop the McpBridge config and token changes. [high] How the Plugins repo restores ProcessHelpers is undefined: its nuget.config is nuget.org only, and the reusable workflow takes no secret. A missing local source folder fails restore (NU1301). -- specify an optional token secret or a prior download step for Plugins CI, how a standalone dev fills the folder, and a committed folder. [high] Nothing gets the nupkg into the Plugins release: dotnet pack does not emit it, and check-release-assets.ps1 fails on the name regex and on more than one version. -- add a release.yml download step (packages:read; the package grants the Plugins repo access), exempt this one package from the same-version rule, require it in the asset list, and add a Pester test. [high] The template nuget.config maps only AiDevHelpers.Plugins.* to feed/, so ProcessHelpers goes to nuget.org and is not found; in submodule mode Loader falls back to the package with no version to pass to get-plugin-packages.ps1. -- add the mapping pattern; say how submodule-mode repos get the nupkg. [medium] No task adds the ProcessHelpers PackageReference or PackageVersion authors need in the template Core and Directory.Packages.props. -- add both, an author doc line, and a test that a scaffolded Core calling CommandRunner builds. [medium] The "same version" test is vacuous: ProjectReference unifies the version in McpBridge regardless. The real skew is Plugins' pinned PackageVersion against McpBridge's submodule. -- test that the two match, or that the package and submodule src trees are equal. [medium] "Pin the submodule to a published commit containing the current pointer" cannot be met: e4e22d7 is not an ancestor of origin/main (squash promotion), though src is identical to published 88fd0e4. -- reword to "src tree equal to the published commit". [medium] The progress test cannot set a short interval or distinct phase: plugin tools take no such arguments (default 15 s, minimum 5 s). -- name the test seam (injectable interval and phase) and the phase plugin calls use. [medium] "Refuses schema 3" reads as refusing every schema 3 plugin. -- say schema 3 with satellites; test that schema 3 without satellites still packs. [medium] "Unlisted satellite" is undefined against the build output. -- define it against the build output, including satellites of host-provided assemblies (ignored, not refused); test that case. [medium] The host version read from the loaded assembly is untestable with 1.1/0.9 stubs, since a hard-coded 1.0 passes them all. -- make the host version injectable and vary it. [medium] The renamed-DLL test passes on file-name exclusion alone unless the renamed file is listed with a correct hash. -- require that, assert the exact SkipReason; the shared-list test asserts reference equality with the host assembly. [medium] No test that the Testing package or plugins dev works for a plugin without ProcessHelpers, with no token or feed entry beyond release assets. -- say the restore test uses a fixture folder (-SourceFolder) before unit 9, built from a locally packed ProcessHelpers. [low] "ProcessHelpers goes stable before any stable Plugins pack" has no owner; the approval covered a prerelease only. -- move it to unit 9 as a gated step. [low] Existing staged plugins with schema 3 satellites are now refused; PluginSample is not in the repos list. -- check PluginSample for satellites; rebuild if any. [low] Each new SkipReason code (own copy, contract name, schema 3 satellite, newer version) needs docs/errors.md, ErrorCatalog and PublicAPI entries (PLG227 onwards). -- say so in the unit.

Depends: none

Decisions (user answers): the host ProcessHelpers is shared with all plugins, user and dev included. An unlisted satellite refuses the whole plugin. Resolution also works in the Plugins repo's own tools. ProcessHelpers is published to GitHub Packages as a prerelease (already run on main, 2026-12-29). The same nupkg also ships in the Plugins release assets, so authors restore without a token; get-plugin-packages.ps1 downloads it. Version detection is major.minor only (accepted). ProgressContext.Current is shared, so plugin heartbeats reach the host sink.

Package wiring: Plugins' nuget.config keeps nuget.org and adds a local source for the downloaded release-asset folder; the GitHub Packages source (with an env-var token, CI only) is added for McpBridge and CI. check-release-assets.ps1 allows the ProcessHelpers nupkg. The reusable Plugins workflow takes no secret on the author path. The plugins new template and scripts/new-plugin-repo.ps1 wire the same local source. Root NuGet.config maps AiDevHelpers.ProcessHelpers to the GitHub Packages source; nuget.ci.config gets the same mapping; local builds and gates need AIDEVHELPERS_NUGET_TOKEN. McpBridge consumes Loader by ProjectReference; ProcessHelpers comes from a conditional ProjectReference when the submodule path exists, otherwise the package. Pin the submodule to a published commit that contains the current pointer; ProcessHelpers goes stable before any stable Plugins pack (TreatWarningsAsErrors would fail NU5104).

- [ ] Failing test: a plugin shipping its own ProcessHelpers copy is refused with a named SkipReason (new code, appended; docs/errors.md, ErrorCatalog and PublicAPI updated).
- [ ] Valid plugin without a copy calls CommandRunner; load context Default; the host's instance (characterization).
- [ ] Stale copy listed in the manifest with its hash, observably different, refused with the same code.
- [ ] Name check: refuse any listed assembly whose metadata assembly name is AiDevHelpers.ProcessHelpers, compared OrdinalIgnoreCase; test a renamed DLL and a case-variant copy. A non-PE or native listed file gets a named refusal; BadImageFormatException is caught. Existing fake-byte verifier fixtures (PluginVerifierTests.cs:116-120) become real stub assemblies; no expected reason changes silently.
- [ ] Contract name: a contract whose assembly metadata name is ProcessHelpers under another id is refused at verify with the new SkipReason, before any load (ContractHost's ContractMismatch is the old path).
- [ ] Shared list: AiDevHelpers.ProcessHelpers is named next to the Abstractions check in PluginLoadContext.Load (PluginActivator.cs:547-563); a VerifiedPlugin test bypasses the verifier, dictionary key exactly AiDevHelpers.ProcessHelpers.dll, observably different loadable assembly. ManifestTool (IsHostProvided) and scripts/pack-plugin.ps1 exclude the DLL from staged output.
- [ ] pack-plugin.ps1 and ManifestTool (--contract, --ide, --common) fail on a listed ProcessHelpers copy; test it.
- [ ] Failing test: ManifestTool and pack-plugin.ps1 each stage a fixture referencing ProcessHelpers; the DLL is neither in the folder nor in plugin.xml; the plugin loads and runs.
- [ ] Failing test for the Plugins tools: plugins dev runs a smoke that invokes a tool calling ProcessHelpers, with no copy, from the packed tool on the release-asset folder; recorded failing without the reference. plugins validate is not the run-time proof (it loads and lists only).
- [ ] Restore test: a scaffolded plugin (template and scripts/new-plugin-repo.ps1, both submodule and standalone) restores the Testing package and ProcessHelpers from the local source without a token.
- [ ] Same version: project.assets.json or deps.json in McpBridge shows one ProcessHelpers version for built-in, host and Loader outputs, and the DLL is the submodule build when the submodule is present.
- [ ] Version: read references from every verified assembly's bytes (Library, IDE, Core, Common); fixtures compile against stub assemblies versioned 1.1 and 0.9; the host version is read from the loaded assembly, not a constant; a newer reference is refused at load with a named reason; equal and older controls pass. Contracts are not tested for this case (System and Abstractions only).
- [ ] Progress: wrap plugin tool calls inside guard.RunAsync (PluginHosting.cs:532-539) with ProgressReporter.RunAsync, so approval and slot waits are not reported as work; the test sends a progressToken, a distinct ProgressPhase and short ProgressInterval, and asserts a note with that phase; a call without a progressToken sends nothing; two concurrent calls receive only their own notes.
- [ ] Schema 4: satellite element (culture, file, hash) in plugin.xsd, reader, model, PublicAPI, ManifestTool and PluginVerifier. Under schema 3 a satellite is refused with its own code. ManifestTool writes SchemaVersion 4 only when satellites exist; a schema 3 output without them is tested. pack-plugin.ps1 handles Satellite entries separately from plain root files, with their hashes, and refuses unlisted satellites (no auto-copy) and schema 3. A round trip test runs pack-plugin then the loader. Rebuild required for staged plugins that carry satellites; CHANGELOG entry.
- [ ] Satellite validation, one test per rule with a valid control: culture pattern (no separators, dots or ..); File ends .resources.dll; a normal entry ending .resources.dll is refused; a Satellite File not ending in it is refused; (culture, file) duplicates refused case-insensitively; metadata culture and name must match (culture, file); traversal or absolute File; hash mismatch; missing file; an unlisted satellite beside a listed one; a non-PE satellite; pack-plugin's copy of these rules. Drop the exclusion at PluginVerifier.cs:65; compare culture\file paths.
- [ ] Load context resolves satellites by (culture, name) from verified bytes, before the shared and family rules; keys do not collide across cultures.
- [ ] Satellite behaviour: translated value differs from neutral and de-DE falls back to de (asserted together); the satellite's load context is the plugin's; CurrentUICulture set and restored; the unload test asserts the satellite loaded before unload. Replace SatelliteResourceAssembliesAreNotLoadedSoNotRefused (PluginVerifierTests.cs:116).
- [ ] Characterization (not failing-first): timeout gives TimedOut; cancel through the tool call's token gives OperationCanceledException; grandchild PID reported and both exit; output cap sets StdOutTruncated.
- [ ] User-origin and dev-origin plugins get the host copy (characterization); old-schema plugin with satellites gets the expected skip reason.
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

Adds public API to that repo (units 3, 5, 7, 8), the Replaces core-category schema type and the new SkipReason values from units 5 and 10, and the ProcessHelpers package dependency from unit 5. The release assets include the ProcessHelpers nupkg (unit 5).

- [ ] Public API baseline updated and the compatibility tests pass.
- [ ] One release; merging to main only with the user's approval.
- [ ] Done: the packages are published and McpBridge pins that commit.

### Unit 10: Carry category policy over to plugin ids (repos: AiDevHelpers.Plugins, McpBridge)
Status: pending
Review: model=sonnet prompt=a127b2b331e8
[high] The ceiling never reaches tool calls: ToolPolicy.Decide reads only the plugin's entry, so a category tightened later is missed. -- add PolicyGate(category, Allow) to each replacing plugin's tool descriptors so Tighten applies live; apply stricter-of in ToolPolicyPluginPolicy.ModeFor for contract calls and actions. [high] Ceiling tests cover only category deny at next start; a deny-only implementation passes. -- add category request with plugin allow (expects Ask), a change with no restart, and contract-call and plugin-action paths. [high] Fresh-install rules contradict: deny for every known id includes replacing plugins, blocking the later allow and carry-over. -- exclude built-ins with a valid Replaces from the deny pass; define known ids (built-in, ProgramData user store, dev folders). [high] Writable-path list misses vs-instances (InstanceRegistry.cs:16) and roslyn-helpers (RoslynRouting.cs:29); locking the root breaks the IDE and Roslyn bridges. -- add them, audit every ProgramData writer, test each still writes. [high] The database root is %ProgramData%\AiDevHelpers itself (StorageLocationProvider.cs:19); OnlyAdminsCanWrite counts WriteData and fails both that and mcp-http. -- define a separate parent predicate (admin owner; no non-admin Delete, DeleteSubdirectoriesAndFiles, ChangePermissions or TakeOwnership); test against real built ACLs. [high] Takeover then read trusts a policy or ids file a user planted while owning the folder. -- record ownership before takeover and rename aside any non-admin-owned policy or ids file; reset child DACLs; test that planted content is not honoured. [medium] Temp-and-rename writers (control\state.json at ServerControl.cs:74, settings files, recent-repos) need create and delete rights in the parent, so per-file ACLs break them. -- state folder-level or inherit-only child rights per path; say which settings.json; test the real write pattern. [medium] IPluginPolicy.ModeFor returns ToolMode?, and PluginHost.Gate reports DeniedByPolicy, so the ids-file SkipReasons have no route. -- name the new Loader seam (public API, unit 9); say how a contract call against an unloaded provider yields the exact skip reason. [medium] Ids-file state tests assert only seed nothing, so a loader blocking everything passes. -- add a control where a non-replacing plugin still loads in each state; require the recorded category to equal the manifest's Replaces; test a stale record. [medium] If this start's seeding fails, the previous ids file still unblocks plugins. -- delete or mark it before seeding; test failure after an earlier success. [medium] "Reseeded on a Replaces change" conflicts with "never loosened or tightened"; the mode is unstated. -- state the rule; assert the exact mode with a user-changed entry. [low] Write and SetPlugin on a non-object root or categories are unspecified; Apply catches only JsonException (PolicyWriter.cs:150). -- refuse, leave the file unchanged; test it. [low] The ids file path and format are undefined. -- put it in mcp-http\policy and name it. QUESTION: When an upgrade changes a built-in's Replaces category and you have already set that plugin's mode, should your mode be kept (new category still a ceiling) or replaced by the new category's mode?

Depends: 1

Unit 1 is done, so its replacement refusals and the Replaces schema type are implemented here. Replaces is a core-category XSD enum: all 20 core categories except server-control (user answer). plugin.xsd:274 changes from PluginId to that enum. A plugin id, server-control and a bad value are InvalidManifest with PLG101 (validation errors return first). A parity test compares the enum with ToolCatalog.Categories minus server-control. The non-built-in refusal is a function shared by PluginDiscovery and PluginTestHost.StartCoreAsync, so the loader, the test host, the list command and the seeder all apply it; new SkipReason values are appended with docs/errors.md, ErrorCatalog and PublicAPI entries. Several built-ins may replace one category, each seeded with the category's mode.

Ceiling (user answer): a replacing plugin is never more permissive than its replaced category. The category's current mode is checked at every start, not only when seeded: a category set to deny denies the replacing plugins too. The seeded id and its category are recorded together; a Replaces change in an upgrade is reseeded.

Unseeded means blocked (user answer): a replacing plugin whose policy cannot be seeded is not loaded at all, so its contracts are not callable either. ToolPolicyPluginPolicy.ModeFor returns Allow with no entry, so the loader and gate check seeding state first. The seeder runs in the Host; its state reaches MCP.Http through an ids file with a defined path, format, ACL (admin write, user read), and states for missing, corrupt and unprotected files, each with a named SkipReason.

Policy: if policy.json is missing, the seeder first writes it with an explicit deny for every known plugin id that has no entry (today's effective mode), so a non-replacing user, dev or built-in plugin keeps its mode on a fresh install. One JsonNode model is used by Apply, Read and the seeder. Duplicate JSON keys: the tree is built from JsonDocument with the last value winning, as ToolPolicy.TryParse does. ReadInto treats null as never allow. PolicyWriteResult.Stored shows the written value for strings only. Comments and trailing commas seed nothing (ToolPolicy's default options reject them).

Seeding: a PolicyWriter method writes policy.json and the ids file (temp file and rename) under one lock. It runs in IHostedService.StartAsync between StartupUpdateService and McpSupervisor; registration moves to an extracted method so the order can be asserted. Any exception except cancellation is caught and logged with path and recovery step; cancellation propagates. It reads built-in manifests from the built-in root only and requires IsProtected. IsAdminOnlyFile and IsProtected move to a shared project named at implementation, with its platform guard or ACL package.

Folder security (user answer: the Host or installer takes ownership of the parents): the Host folder under %ProgramData%\AiDevHelpers is locked for the user except the writable paths the unit lists: logs, control\state.json, the settings schema, index and database root, settings.json, recent-repos.json, tray, versions, and mcp-http\status.json. Each path's ACL is listed and tested on the built DirectorySecurity. mcp-http\status.json gets create and write-file rights only, with no delete-child or modify on the parent, and the policy folder blocks inheritance. Existing user-owned children are re-owned or rewritten by the installer; an existing status.json keeps its owner and ACL until rewritten. Order: reparse check on the parents, take ownership, set ACLs (creating the folder first on a fresh install), then owner and reparse checks on the policy folder, policy.json and ids file (refuse only if takeover fails); then read. Existence is separate: FileNotFound or DirectoryNotFound only counts as absent. Predicates are injected for tests; the real DirectorySecurity builder's owner and rules are tested directly, plus the order of calls. A warning with path and recovery step is logged on every refusal.

Strict read by value kind: for the replaced category's value, null or an unknown string reads as request; bool, number, object or array skips that category's plugins only and records no id for them. Unrelated entries are preserved. A non-object root, non-object categories or missing categories property seeds nothing. Existing entries are never loosened or tightened; an id with an existing entry is recorded as seeded, so removal is not re-seeded. Absent category, or no policy file, writes an explicit allow for the plugin id. A built-in id failing the PluginId regex is skipped with a logged warning. A corrupt ids file seeds nothing and logs a warning.

- [ ] Failing test: Replaces="containers-wsl" reads valid in schema 4; Replaces="acme.containers" and server-control are InvalidManifest with PLG101 exactly (each with a valid control); a non-built-in manifest with a valid core value is skipped with its SkipReason through StartInHostAsync (User and Dev), the loader and the list command, with a built-in control. server-control is characterization (already refused by the PluginId pattern today). Update ManifestSchema4Tests.ReplacesIsRefusedUnderSchemaThreeAndAcceptedUnderFour to a core value.
- [ ] Parity test: the enum equals ToolCatalog.Categories minus server-control.
- [ ] Failing test: a policy with containers-wsl deny gives Container and WSL plugin ids deny; a valid built-in is seeded in the same run (positive control).
- [ ] Ceiling: a category set to deny after seeding denies the replacing plugins at the next start; a category set to allow with the plugin seeded as deny stays deny.
- [ ] Round trip: the seeded file parses with ToolPolicy.TryParse; Decide on a plugin tool returns Allow, Refuse and Ask for allow, deny and request.
- [ ] Fresh install (no policy.json): a non-replacing user, dev and built-in plugin keeps its effective mode across a seed.
- [ ] Strict read for each JSON kind (null, bool, number, object, array, unknown string) in the category value and unrelated entries, with expected results; duplicate keys (last wins) through Write, SetPlugin and the seeder; comments and trailing commas seed nothing; non-object root; non-object categories; missing categories property; an unrelated top-level property survives; a tray or CLI write after seeding keeps preserved values after Write and SetPlugin.
- [ ] Absent category or no policy file: explicit allow written for the plugin id; both tested.
- [ ] Existing entries: allow with category deny stays allow (while the category is allow); deny with category allow stays deny; category request and allow both carry over; an existing entry, then removal, then a second run does not re-add it.
- [ ] Unseeded means blocked: seeding fails, the category is deny, the plugin is not loaded and a contract call is refused with the exact skip reason; a control where seeding succeeds lets the same call work; seeding succeeds for one plugin and fails for another.
- [ ] Ids file states: missing, corrupt and unprotected each seed nothing in the loader with a named SkipReason, tested in MCP.Http.
- [ ] Unreadable or locked policy.json (held open exclusively) seeds nothing; access denied is an error, not absent.
- [ ] Owner and reparse, injected: a junctioned policy folder or parent seeds nothing; a non-admin-owned policy folder, policy.json, ids file or mcp-http folder each seeds nothing before takeover; takeover then succeeds on an upgrade with user-owned folders; a takeover that fails seeds nothing. Each flips only its predicate from an all-pass control that seeds. Parents include the AiDevHelpers root.
- [ ] Folder ACL tests: each writable path's ACL on the built DirectorySecurity; mcp-http\status.json has no delete-child rights on its parent; the policy folder blocks inheritance; an existing status.json keeps its owner and ACL until rewritten.
- [ ] Composition: default construction uses the real IsProtected and IsAdminOnlyFile; the hosted-service order is asserted on the extracted registration method.
- [ ] Lock: signal thread start; from a hook, PolicyWriter.SetPlugin on another thread does not finish while the seeder holds the lock (bounded wait); both entries present afterwards; the test fails with the lock removed.
- [ ] Write order: a crash between the policy write and the ids write converges on next start; a corrupt ids file seeds nothing and logs the warning.
- [ ] Second run does not re-add a removed entry; a user-changed mode survives restart; an upgrade that adds Replaces or changes its category is reseeded.
- [ ] Two plugins replacing one category are both seeded; a built-in without Replaces seeds nothing and records no id; a user or dev root manifest with a valid Replaces seeds nothing and records no id; an id skipped for a bad category value is not recorded.
- [ ] Any exception during seeding (InvalidOperationException, TimeoutException, IOException after the lock retry) does not escape StartAsync; cancellation propagates.
- [ ] An invalid manifest is not recorded and is seeded once fixed (separate test from the corrupt-policy case).
- [ ] Validator, LoadCheck and SmokeRunner discover as BuiltIn; documented as accepted for plugins validate.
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

The staged updater already mirrors files and rolls back, and HostPluginTrust refuses user-writable or linked folders. service-install.ps1 lines 115-117 already clear $target\Plugins before copying, so a removed built-in is not left behind; the remaining work is the re-pin and the tests below. After an apply the old Host code is still running, so it cannot seed for the new files. The installer also sets the parent-folder ownership and ACLs unit 10 specifies.

- [ ] Failing test: after reinstall a removed built-in is gone (asserts the existing clear still runs).
- [ ] Re-pin the script hash after any change to service-install.ps1.
- [ ] After an update apply, do not start MCP.Http until the Host has restarted on the new files; seed (unit 10) then; the seeder skips the run that applied the update (signal defined here).
- [ ] Installer sets %ProgramData%\AiDevHelpers owner and ACLs as unit 10 specifies; a test asserts it.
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
