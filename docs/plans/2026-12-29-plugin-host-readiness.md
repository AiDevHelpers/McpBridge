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
Change: Unit 5 and unit 10 reviews recorded (34e8a796, 16c6f203). User answer: on an upgrade that changes a built-in's Replaces category, the plugin keeps its set mode and the new category is a ceiling. Units 5 and 10 rewritten with the findings; the McpBridge config and token steps are dropped (Common already references the submodule). Units 1 and 2 kept.
Change: Unit 5 and unit 10 reviews recorded (c4ab6943, 99dbf397). User answers: ProcessHelpers also publishes its nupkg as an anonymous release asset on its own repo (fork CI and submodule-mode repos use it); a replaced category set to request leaves button actions on click-as-approval, as for other plugins. Units 5 and 10 rewritten with the findings. Units 1 and 2 kept.
Rechecks: plan=6 implementation=0 reset=0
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
Review: model=sonnet prompt=66156b73bf5b
[high] No GitHub release asset exists; ProcessHelpers' ci.yml only pushes to GitHub Packages and makes no release. -- add an ordered step: upload the existing 88fd0e4 nupkg to a tagged release, or change the workflow, republish and re-pin; state the tag and asset URL. [high] The pin cannot be read from Plugins: the version file sits in ProcessHelpers, and get-plugin-packages.ps1 needs a Plugins -Version and SHA256SUMS. -- commit version, tag, commit and nupkg SHA-256 in Plugins; add a ProcessHelpers-only download mode that verifies the hash; test mismatch, missing asset and no -Version. [high] Removing the plugins-version gate breaks callers: submodule and scaffolded repos pass no version, and new-plugin-repo repos lack the script at root. -- keep the Plugins-package download gated; add a separate always-run ProcessHelpers step with a defined script path; test each caller shape. [high] ProgressReporter has no stop token, and its PeriodicTimer sends the first note only after 15 s, so "at least one note per call" fails for short calls. -- add a token parameter linked to the guard's token; send an immediate note or reword the test to a held call. [medium] Contract-gate approvals run inside the work delegate (PluginCalls.cs:67), so "no notes during approval" is false there. -- add a pause around in-call approval, or limit the claim to tool approval and slot waits; test a contract call that asks. [medium] The CI bullet still says pass secrets and grant packages:read, which no longer applies. -- delete it. [medium] The scaffolded caller is a uses: reusable job and cannot have steps; release.yml cannot copy into artifacts/ inside the reusable job. -- put both in build-test-pack.yml, or in a named job that uploads the packages artifact. [medium] The new root mapping breaks restore with an empty feed/ in ci.yml's scripts job, new-plugin.Tests.ps1, trials/run-trial.ps1 and the README. -- add the download or feed copy to each. [medium] Existing repos (PluginSample) map ProcessHelpers to nuget.org via *, so restore fails or takes a squatted package. -- change PluginSample in this unit and name the upgrade doc. [medium] The version-skew check names no test or repo and Plugins has no ProcessHelpers source. -- name a McpBridge test comparing the submodule's src tree hash with the pin; ensure CI fetches enough history. [medium] Release changes have no tests. -- Pester cases for check-release-assets.ps1 (ProcessHelpers missing, wrong version versus pin, an extra non-allowed package, the same-version rule still enforced); a test that the pin matches Directory.Packages.props in both Plugins and the template. [low] The plugins dev proof still passes with Cli's reference removed, since Testing brings it transitively. -- record the failing run with both removed. [low] The Done line omits the ProcessHelpers repo; the order is ProcessHelpers release, pin, Plugins, McpBridge. -- add it. QUESTION: A GitHub release asset did not exist at the approved publish. Approve a further merge to ProcessHelpers main (new version and pin), or upload the existing 88fd0e4 nupkg to a new public release? QUESTION: Reserve the AiDevHelpers ID prefix on nuget.org, so repos without the feed mapping cannot pull someone else's AiDevHelpers.ProcessHelpers?

Depends: none

Decisions (user answers): the host ProcessHelpers is shared with all plugins, user and dev included. An unlisted satellite refuses the whole plugin. Resolution also works in the Plugins repo's own tools. Version detection is major.minor only (accepted). ProgressContext.Current is shared, so plugin heartbeats reach the host sink. ProcessHelpers is published as a prerelease to GitHub Packages (already run on main, 2026-12-29; src equals the published commit 88fd0e4, recorded in the repo). ProcessHelpers also publishes the same nupkg as an anonymous release asset on its own repo, so fork CI and submodule-mode repos restore without a token. A stable ProcessHelpers is a gated step in unit 9 with its own approval.

Publish and pin (ProcessHelpers repo): its release workflow attaches the nupkg to the release; the version string and commit are recorded in a committed file the Plugins repo reads. No McpBridge config or token change: Common already references the submodule.

Package wiring (Plugins):
- Referencing projects: Testing and Cli reference AiDevHelpers.ProcessHelpers by PackageReference; Loader takes only the name string. McpBridge's build is unchanged.
- Plugins' root nuget.config keeps nuget.org and adds a packageSourceMapping for AiDevHelpers.ProcessHelpers to the local feed/ source; feed/ is committed with a .gitkeep. scripts/get-plugin-packages.ps1 fills feed/ from the release asset at the pinned version; local developers run it once. The template nuget.config maps AiDevHelpers.ProcessHelpers to feed/ as well as AiDevHelpers.Plugins.*.
- CI: ci.yml and release.yml pass secrets and grant packages:read where needed; the download step (get-plugin-packages.ps1) runs before restore in both callers and in the reusable build-test-pack.yml, which always downloads (the plugins-version gate is removed). The scaffolded caller (new-plugin-repo.ps1) writes the same steps. Forks download anonymously from the release asset, so no forks exclusion is needed.
- Release: release.yml attaches the ProcessHelpers nupkg to the Plugins release and copies it into artifacts/ for check-release-assets and SHA256SUMS. check-release-assets.ps1 allows this one package name, exempt from the same-version rule, and requires it.
- Plugins adds the version to Directory.Packages.props (PackageVersion); the template Core gets a PackageReference and its Directory.Packages.props gets the same PackageVersion, in submodule mode too. Author doc line.
- PluginSample and existing scaffolded repos: their nuget.config gains the mapping, or the upgrade steps say so.

- [ ] Failing test: a plugin shipping its own ProcessHelpers copy is refused with a named SkipReason (new code; PLG code, docs/errors.md, ErrorCatalog and PublicAPI entries). Every new code in this unit (own copy, contract name, newer version, satellite under schema 3, non-PE) is tested to be in the catalog.
- [ ] Valid plugin without a copy calls CommandRunner; load context Default; the host's instance (characterization).
- [ ] Stale copy listed in the manifest with its hash, observably different, refused with the same code.
- [ ] Name check: a listed file whose metadata assembly name is AiDevHelpers.ProcessHelpers is refused, OrdinalIgnoreCase, with the exact SkipReason; test a renamed DLL listed with a correct hash and a case-variant copy. A non-PE or native listed file gets a named refusal; BadImageFormatException is caught. Existing fake-byte verifier fixtures (PluginVerifierTests.cs:116-120) become real stub assemblies; no expected reason changes silently.
- [ ] Contract name: a contract whose assembly metadata name is ProcessHelpers under another id is refused at verify with the new SkipReason, before any load.
- [ ] Shared list: AiDevHelpers.ProcessHelpers is named next to the Abstractions check in PluginLoadContext.Load (PluginActivator.cs:547-563); a VerifiedPlugin test bypasses the verifier, dictionary key exactly AiDevHelpers.ProcessHelpers.dll, observably different loadable assembly, asserting reference equality with the host assembly. ManifestTool (IsHostProvided) and scripts/pack-plugin.ps1 exclude the DLL from staged output.
- [ ] pack-plugin.ps1 and ManifestTool (--contract, --ide, --common) fail on a listed ProcessHelpers copy; test it in the Plugins repo's Pester file (named at implementation; Plugins has no ManifestTool test project).
- [ ] Failing test: ManifestTool and pack-plugin.ps1 each stage a fixture referencing ProcessHelpers; the DLL is neither in the folder nor in plugin.xml; the plugin loads and runs.
- [ ] Failing test for the Plugins tools: plugins dev runs a smoke that invokes a tool calling ProcessHelpers, with no copy, from the packed tool on the feed folder; recorded failing without the reference. plugins validate is not the run-time proof.
- [ ] Restore test: a clean restore with no local cache, for a scaffolded plugin in submodule and standalone mode (new-plugin-repo.ps1) and for PluginSample; a plugin without ProcessHelpers restores and runs with no token.
- [ ] Version skew: pin the published commit or tag in the repo and test that src equals it (not a Nerdbank version match).
- [ ] Version: read references from every verified assembly's bytes (Library, IDE, Core, Common); fixtures compile against stub assemblies versioned 1.1 and 0.9; the host version is injectable and varied in the test; a newer reference is refused at load with a named reason; equal and older controls pass. Contracts are not tested for this case.
- [ ] Progress: a named seam (injectable interval and phase); plugin calls use a named phase. ProgressReporter wraps inside guard.RunAsync (PluginHosting.cs:532-539); PluginCallGuard's Task.Run stops the pulse on the guard's token or return, so it sends nothing after the response; test a timed-out call that ignores cancellation. Tests: each call with a token gets at least one note; the plugin tool sees a non-null ProgressContext.Current; no notes during approval or slot waits; a call without a token sends nothing; two concurrent calls receive only their own notes.
- [ ] Schema 4: satellite element (culture, file, hash) in plugin.xsd, reader, model, PublicAPI, ManifestTool and PluginVerifier. Under schema 3 a satellite is refused with its own code. ManifestTool writes SchemaVersion 4 only when satellites exist; a schema 3 output without satellites still packs (tested). pack-plugin.ps1 handles Satellite entries separately from root files, with hashes, and refuses a satellite in the build output that is not listed; satellites of host-provided assemblies are ignored, not refused (tested). A round trip runs pack-plugin then the loader. PluginSample is checked and rebuilt if it has satellites. CHANGELOG entry.
- [ ] Satellite validation, one test per rule with a valid control: culture pattern (no separators, dots or ..); File ends .resources.dll; a normal entry ending .resources.dll is refused; a Satellite File not ending in it is refused; (culture, file) duplicates refused case-insensitively; metadata culture and name must match (culture, file); traversal or absolute File; hash mismatch; missing file; an unlisted satellite beside a listed one; a non-PE satellite; pack-plugin's copy of these rules. Drop the exclusion at PluginVerifier.cs:65; compare culture\file paths.
- [ ] Load context resolves satellites by (culture, name) from verified bytes, before the shared and family rules; keys do not collide across cultures. A change to the file after Verify does not change the translation (the loader uses the verified bytes).
- [ ] Satellite behaviour: translated value differs from neutral and de-DE falls back to de (asserted together); the satellite's load context is the plugin's; CurrentUICulture set and restored; the unload test asserts the satellite loaded before unload. Replace SatelliteResourceAssembliesAreNotLoadedSoNotRefused (PluginVerifierTests.cs:116).
- [ ] Characterization (not failing-first): timeout gives TimedOut; cancel through the tool call's token gives OperationCanceledException; grandchild PID reported and both exit; output cap sets StdOutTruncated.
- [ ] User-origin and dev-origin plugins get the host copy (characterization); an old-schema plugin with satellites gets the expected skip reason.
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
Review: model=sonnet prompt=7acc3ee90d4f
[high] "Delete or mark the previous ids file before seeding" destroys the records removal and reseed depend on; a crash mid-seed loses them. -- read the records first, mark the state invalid while keeping them, rewrite atomically; test a crash between mark and rewrite on a second run with a removed entry; give a recovery step for a corrupt ids file, which otherwise blocks replacing plugins forever. [high] The Optional-require path cannot work: with the provider unloaded no proxy is registered (PluginActivator.cs:362-366), so there is no call to fail. -- register a stub proxy that throws with the reason, or drop the clause and test that the service is absent and logged. [high] "The skip reason reaches the consumer's skip message" is false: the resolver emits a fixed message (ContractResolver.cs:121), and PluginHost.Gate reports only DeniedByPolicy or NotTrusted (PluginHost.cs:113-124). -- specify the API: a blocked id to (SkipReason, message) map in PluginLoadOptions used by the gate and resolver; assert the reason text in the consumer's message. [high] A policy.json set aside as non-admin-owned then looks absent, and replacing plugins get an explicit allow, so a category deny is lost. -- when a file was set aside, block the replacing plugins or seed them deny; test a set-aside file that held containers-wsl deny. [high] Folder ACL write tests pass with a wrong or over-broad ACL, especially under elevated CI where Administrators have full control. -- run them with a filtered or non-admin token (fail or skip visibly if elevated); pair each with a forbidden action that must fail (delete or rename of policy, mcp-http or policy.json). [medium] The upgrade test passes with no upgrade handling, because existing entries are never touched. -- use plugin allow with a new category deny; assert the ids record names the new category, the plugin is not stale, and ModeFor returns Deny. [medium] Plugin actions are tested only under request; an action ignoring the ceiling under deny would pass. -- add: category tightened to deny live, the button action refused and audited denied, with an allow control. [medium] Inherit-only child rights on the AiDevHelpers root can give users Delete on mcp-http itself. -- limit them to files or protect mcp-http's DACL; test effective rights give no Delete on mcp-http or policy. [medium] Non-string category values have two rules (line 191 request, line 197 skip the category); a tray write may turn true into request, unblocking seeding. -- state which layer does what; test seeding after a tray write. [medium] A built-in id failing the PluginId regex is skipped with a warning, with no stated load outcome. -- say it is blocked as unseeded; test it. [low] Unit 10 bundles schema, ceiling, seeder and takeover with ACLs, the riskiest part. -- split takeover and ACLs into their own unit landing before the seeder. QUESTION: When an upgrade changes a Replaces category and the seeded mode was never changed by you, should the plugin keep the seeded mode (possibly a stale deny) or take the new category's mode? QUESTION: If takeover sets aside a user-owned policy.json, should replacing plugins be blocked until you re-apply policy, or seeded allow as on a fresh install?

Depends: 1

Unit 1 is done, so its replacement refusals and the Replaces schema type are implemented here. Replaces is a core-category XSD enum: all 20 core categories except server-control (user answer). plugin.xsd:274 changes from PluginId to that enum. A plugin id, server-control and a bad value are InvalidManifest with PLG101. The parity test lives in McpBridge and compares the enum with ToolCatalog.Categories minus server-control. The non-built-in refusal is a function shared by PluginDiscovery and PluginTestHost.StartCoreAsync, so the loader, the test host, the list command and the seeder apply it; new SkipReason values are appended with docs/errors.md, ErrorCatalog and PublicAPI entries. Several built-ins may replace one category, each seeded with the category's mode.

Ceiling (user answers): a replacing plugin is never more permissive than its replaced category, checked at every start and on every tool and contract call. Mechanism: each replacing plugin's tool descriptors carry PolicyGate(category, Allow), so a later tighten of the category applies live; ToolPolicyPluginPolicy.ModeFor applies the stricter of the plugin's mode and the category. The id-to-category map is built from protected built-in manifests before LoadAll (not from seeded.json) and injected. Loosening a category needs a restart. On an upgrade that changes a built-in's Replaces category, the plugin keeps its set mode and the new category is the ceiling (user answer). Plugin actions under a request category follow click-as-approval, as other plugins do today (user answer); only tool and contract calls ask. Ceiling tests name the replacing plugin as provider and as caller, and cover host-service calls (AllowHost), under deny and request.

Unseeded means blocked (user answer): a replacing plugin whose policy cannot be seeded is not loaded, so its contracts are not callable either. ToolPolicyPluginPolicy.ModeFor returns Allow with no entry, so the loader and gate check the seeding state first. A consumer that requires the contract is refused at resolve time as MissingContract (PluginHost.cs:79-93), so the skip reason reaches the consumer's skip message; an Optional require's call carries the ids-file reason through a named seam into ContractResolver and ContractConsumer (ContractConsumer.cs:55, :66), tested. The ids file is mcp-http\policy\seeded.json (admin write, user read), with states missing, corrupt, unprotected and stale, each a named SkipReason. Before seeding, the previous ids file is deleted or marked.

Policy: if policy.json is missing, the seeder writes it with an explicit deny for every known plugin id that has no entry, except built-ins with a valid Replaces (not in the deny pass; they are seeded). Known ids: built-in manifests, the ProgramData user store and the dev folders. The outcome per plugin is asserted: a stored deny entry and DeniedByPolicy from the loader. One JsonNode model is used by Apply, Read and the seeder. Duplicate JSON keys: the tree is built from JsonDocument with the last value winning. ReadInto and Stored treat null as never allow, and a non-string value as request (as ToolPolicy reads it). Write, SetPlugin, Read and Apply on a non-object root or non-object categories refuse and leave the file unchanged. Comments and trailing commas seed nothing.

Seeding: a PolicyWriter method writes policy.json and the ids file (temp file and rename) under one lock. It runs in IHostedService.StartAsync between StartupUpdateService and McpSupervisor; registration moves to an extracted method so the order can be asserted. Any exception except cancellation is caught and logged with path and recovery step; cancellation propagates. It reads built-in manifests from the built-in root only and requires IsProtected. IsAdminOnlyFile and IsProtected move to a shared project named at implementation, with its platform guard or ACL package.

Folder security (user answer: the Host or installer takes ownership of the parents): %ProgramData%\AiDevHelpers is locked for the user except the paths the unit lists, each with its rights: logs, control\state.json, the settings schema, index and database root, settings.json, config.json (SettingsResolver.cs:16), recent-repos.json, tray, versions, vs-instances (InstanceRegistry.cs:16), roslyn-helpers (RoslynRouting.cs:29), and mcp-http\status.json. The database root is %ProgramData%\AiDevHelpers itself (StorageLocationProvider.cs:19); a separate parent predicate applies to it and to mcp-http: an admin owner and no non-admin Delete, DeleteSubdirectoriesAndFiles, ChangePermissions or TakeOwnership. Temp-and-rename writers (control\state.json at ServerControl.cs:74, settings files, recent-repos) get folder-level or inherit-only child rights, stated per path. mcp-http\status.json gets create and write-file rights only; the policy folder blocks inheritance. Takeover touches only the folders the unit names: it never recurses into DACL-protected children, which keep their ACLs (script-helper's private and admin-only folders and per-requester queues). Order: reparse check on the parents; record each named folder's and file's owner before takeover; take ownership; set ACLs (creating the folder first on a fresh install); then owner and reparse checks on the policy folder, policy.json and ids file. A non-admin-owned policy.json or ids file recorded before takeover is renamed aside and not read; a takeover that fails seeds nothing. Existence is separate: FileNotFound or DirectoryNotFound only counts as absent. Predicates are injected for tests; the real DirectorySecurity builder is tested against the built ACLs, plus the order of calls.

Strict read by value kind: for the replaced category's value, null or an unknown string reads as request; bool, number, object or array skips that category's plugins only and records no id for them. Unrelated entries are preserved. Existing entries are never loosened or tightened, except a reseed after a Replaces change keeps the user's mode, the category acting as ceiling. An id with an existing entry is recorded as seeded, so removal is not re-seeded. Absent category, or no policy file, writes an explicit allow for the plugin id. A built-in id failing the PluginId regex is skipped with a logged warning. A corrupt ids file seeds nothing and logs a warning.

- [ ] Failing test: Replaces="containers-wsl" reads valid in schema 4; Replaces="acme.containers" and server-control are InvalidManifest with PLG101 exactly (each with a valid control); a non-built-in manifest with a valid core value is skipped with its SkipReason through StartInHostAsync (User and Dev), the loader and the list command, with a built-in control. server-control is characterization. Update ManifestSchema4Tests.ReplacesIsRefusedUnderSchemaThreeAndAcceptedUnderFour to a core value.
- [ ] Parity test (McpBridge): the enum equals ToolCatalog.Categories minus server-control.
- [ ] Failing test: a policy with containers-wsl deny gives Container and WSL plugin ids deny, asserted in the stored policy.json entries and the ids-file records; a seeded allow and a seeded request case too (the ceiling alone must not make the test pass without seeding).
- [ ] Ceiling, tool and contract paths: category deny denies the replacing plugins at the next start and after a live change (tightening) with no restart; start from allow, then tighten, to test the live change; category request with plugin allow gives Ask for tool and contract calls; category allow with plugin deny stays deny; the provider, the caller and host-service calls are each tested under deny and request, asserting the approval channel was asked for request; a no-call-scope AskAsync is distinguished from deny.
- [ ] Plugin actions: under a request category a replacing plugin's button action runs on click (click-as-approval), asserted.
- [ ] Round trip: the seeded file parses with ToolPolicy.TryParse; Decide on a plugin tool returns Allow, Refuse and Ask for allow, deny and request.
- [ ] Fresh install (no policy.json): a stored deny entry for each non-replacing known plugin and DeniedByPolicy from the loader; built-ins with a valid Replaces are not in the deny pass and are seeded.
- [ ] Strict read for each JSON kind (null, bool, number, object, array, unknown string) in the category value and unrelated entries, with expected results; duplicate keys (last wins) through Write, SetPlugin and the seeder; a non-string category value stored and read as request; comments and trailing commas seed nothing; non-object root and non-object categories refuse and leave the file unchanged on Write and SetPlugin; an unrelated top-level property survives; a tray or CLI write after seeding keeps preserved values.
- [ ] Absent category or no policy file: explicit allow written for the plugin id; both tested.
- [ ] Existing entries: allow with category deny stays allow (while the category is allow); deny with category allow stays deny; category request and allow both carry over; an existing entry, then removal, then a second run does not re-add it.
- [ ] Upgrade with a changed Replaces category: the user's set mode is kept, the new category is the ceiling; asserted with the exact mode.
- [ ] Unseeded means blocked: seeding fails, the category is deny, the plugin is not loaded; a consumer requiring the contract gets the skip message, and an Optional require's call gets the ids-file reason through the named seam; a control where seeding succeeds lets the same call work; seeding succeeds for one plugin and fails for another.
- [ ] Ids-file states (missing, corrupt, unprotected, stale category) tested in MCP.Http: each blocks only the replacing plugins, with a control where a non-replacing plugin still loads; a stale record with a different category is not honoured; a failure after an earlier success blocks again.
- [ ] Unreadable or locked policy.json (held open exclusively) seeds nothing; access denied is an error, not absent.
- [ ] Owner and reparse, injected: a junctioned policy folder or parent seeds nothing; a non-admin-owned policy folder, policy.json, ids file or mcp-http folder each seeds nothing before takeover; takeover then succeeds on an upgrade with user-owned folders, and a planted policy or ids file recorded before takeover is renamed aside and not honoured; a takeover that fails seeds nothing. Each flips only its predicate from an all-pass control that seeds. Parents include the AiDevHelpers root.
- [ ] Takeover scope: script-helper's private and admin-only folders and per-requester queues keep byte-identical ACLs after takeover; no recursion into DACL-protected children.
- [ ] Folder ACL tests against the real built DirectorySecurity: each listed writable path including config.json, vs-instances and roslyn-helpers; each writer (ServerControl.cs:74, settings, recent-repos, logs, index, database root) performs its real write pattern and succeeds; ScriptHelper setup still works under the locked root; mcp-http\status.json has no delete-child rights on its parent; the policy folder blocks inheritance; an existing status.json keeps its owner and ACL until rewritten.
- [ ] Composition: default construction uses the real IsProtected and IsAdminOnlyFile; the hosted-service order is asserted on the extracted registration method.
- [ ] Lock: signal thread start; from a hook, PolicyWriter.SetPlugin on another thread does not finish while the seeder holds the lock (bounded wait); both entries present afterwards; the test fails with the lock removed.
- [ ] Write order: a crash between the policy write and the ids write converges on next start; a corrupt ids file seeds nothing and logs the warning.
- [ ] Second run does not re-add a removed entry; a user-changed mode survives restart; an upgrade that adds Replaces is seeded.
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
