# Plugin system 2 of 9 (E): config sections, logging and the authoring kit
State: archived
Change: Whole-plan review: E keeps only what plan B needs (config sections, logging, secret keys via the secrets contract); filters, instruction injection, dogfood, diagnostics and tray move to plan F
Change: Developer experience for AI-authored plugins: manifest generated from code, validator with stable error codes, analyzers, scaffolder, AI-facing docs, one-shot dev loop and an AI author trial
Change: The user chose a new unit after unit 3 for the McpBridge side of unit 3; remaining units restated with their review changes folded in.
Change: User decisions 2026-12-28: release after units 9-10 (new unit 11); packages stay GitHub release assets; scaffolds assume a third-party author. Unit 8 review folded in.
Change: Unit 11 review findings and the person's answers of 2026-12-29
Branch: feat/plugin-shared-services
Worktree: F:\source\McpBridge-wt\plugin-shared-services

## Units

### Unit 1: Unit 1: Config and logging contracts (repo: AiDevHelpers.Plugins)
Status: done
Review: model=sonnet prompt=2af0754970b7
[high] Removing IPluginContext.Configuration and changing PluginLoadOptions breaks McpBridge (PluginHosting, tests, benchmarks, fixture) and tools/PluginCheck -- change them in this unit with the submodule bump. [high] Loader implements IPluginSettings from manifest defaults; PluginLoadOptions gets value source, change event, CurrentRepository and secret resolver, copied by WithTakenNames; secrets use async time-bounded GetSecretAsync. [high] Add Object and Unknown=0 to SettingKind; do not add SettingSource/SettingValue (exist in ConfigHelper). [high] Async-disposable-only services throw on Dispose -- bounded StartAsync/StopAsync/DisposeAsync, started off-thread. [medium] Hosting.Abstractions: add version, update CLAUDE.md dependency rule, host-provided list in both pack-plugin.ps1. [medium] Schema 3: separate tool-danger type and manifest property, keep Tools; move newer-version test to 4; refuse 3-only content declared as 2 with a PLG11x code. [medium] Include the PLG catalog and SkipReason mapping here. [medium] Apply id/version scope around each Log call, capture it, register ILogger<>.
Commit: 5c3f5e25

Depends on plan A (docs/plans/2026-12-16-plugin-system.md). Assume plugins are written mostly by AI agents: every unit below favors machine-checkable rules, stable error codes and short, copyable examples over prose. Adds to Abstractions and the manifest, each with a failing test first, PublicAPI baseline updated, new package released:
1) Logging is an interface: plugins get Microsoft.Extensions.Logging ILogger<T> / ILoggerFactory from IPluginContext, nothing host-specific; the host fixes the category to the plugin id and adds plugin id and version as scope.
2) Config sections: declared sections with a name (the plugin id), scope (global, repo or both), and keys each with type (bool, text, number, list, object), default, description, allowed values, a secret flag and the display model of unit 3 (descriptors, kinds, scope modes, actions and hints for the tray Plugins tab and the IDE settings pages). Plugins read them through IPluginSettings (typed Get<T>, repo over global as SettingsResolver does today, change notification). Declared so a host can render and validate without loading the plugin.
3) Secret keys: a key flagged secret is never stored in the settings JSON; it is resolved through the optional secrets/1 contract (plan D builds the Secrets plugin and keeps the vault and TPM protection in the Host). Without a provider, a secret key cannot be set and reads as unset.
Extend the plugin test host (plan A unit 5) with fake IPluginSettings and logger capture. Write the design into the Plugins repo docs/design.md.

Hosted services (carried from plan A unit 6): a plugin registers a hosted service through IPluginContext (the plugin still never sees the host's service collection), and the plugin test host starts and stops it. TDD: registration, start and stop in the test host.

Review changes (override the text above where they differ):
- Logging and test-host log capture already exist. Wrap the logger factory (AddProvider and Dispose do nothing, category fixed, id and version scope), register ILogger<> in the plugin provider, capture scopes. IPluginContext.Configuration is removed in favor of IPluginSettings; update the sample and fixtures.
- This unit holds the setting descriptor and its enums (from unit 3), numbered explicitly, and manifest schema version 3: XSD, model, reader and rules for config keys, tool category and danger, capabilities (tests: version 2 still loads; version 3 content declared as 2 is refused).
- Secrets: a host-side resolver interface scoped by plugin id, which plan D adapts to secrets/1; test a fake that throws or hangs.
- IPluginSettings uses the ambient repo of the call and global values outside a call; test two repos at once.
- Hosted services: reference Hosting.Abstractions, add AddHostedService<T>, one bounded start/stop on LoadedPlugin shared by host and test host, and the host-provided entry in pack-plugin.ps1. Test a throwing start, a blocking start, an async-disposable-only service, dispose without start, and go through PluginHost.LoadAll.
- Create docs/design.md in the Plugins repo.

### Unit 2: Unit 2: Dynamic config sections in the host (repo: McpBridge)
Status: done
Review: model=sonnet prompt=7bf160f500e5
[high] Scope defaults to GlobalAndRepo (xsd, descriptor, reader): default to GlobalOnly in Plugins. [high] PluginActivator already starts hosted services and PluginSet stops them: keep that lifecycle, add failure and later-fault reporting on LoadedPlugin. [high] Invalid values fall back silently: one public validator in Plugins (loader, CLI, status) with a new PLG code. [high] SettingsWriter.Existing overwrites unreadable files (a test asserts it): refuse, handle in tray callers; SettingsFile.Load skips the plugins key. [high] config set/reset elevation protects nothing while values are in the tray-writable config.json: user decision. [high] "Also here" needs unit 3 types and plan F renderers: move out of unit 2 (user decision). [medium] Set CurrentRepository from RepoSettingsFile.FindRepoRootFromFolder(ChatRequest.CurrentFolder); background contract refusal only needs a test. [medium] Shared service in ConfigHelper; move ScriptHelper AuditLog to Common; secret set refuses, no resolver built.
Commit: d678921e

The ConfigHelper SettingKeys registry is static (toggles with defaults, value keys, global-only toggles). Make it extensible: plugin sections live under plugins.<plugin id> in the global and repo settings files, scope enforced (a global-only key in a repo file is ignored and reported). Discovery supplies sections from manifests, so schema is known without loading code. Keep-config rule, tested: a section whose plugin is not installed, not discovered, denied, failed or not yet enabled is preserved exactly (reads and writes round-trip unknown and inactive sections untouched, including key order and values), is never deleted by the tray or SettingsWriter, and is never an error; hosts show it as inactive. An error or warning is raised only for an enabled plugin whose own section has an invalid value: it is reported on that plugin's status with a stable error code, the plugin gets the key's default, nothing is rewritten, startup never fails. Keys removed from a newer manifest stay in the file. One shared settings service (read, validate, write with atomic replace, change notification, audit entry) is used by the host, the CLI and the tray editor, and the CLI gets plugins config get, set and reset <id> [key] [--scope global|repo] [--repo <path>] in this unit so the plan A milestone can configure plugins before the tray editor (plan F unit 8) exists. Secret keys use the secrets/1 provider when present, are redacted in all output, and are never written to the JSON. Existing static keys keep working; old skills.* toggles of migrated helpers (for example skills.wslTools) are handled in the migration plans, which ask the user before any compatibility mapping. TDD: round-trip of unknown sections, plugin removed then re-added, denied plugin keeps config, repo vs global precedence, global-only key in a repo file, invalid value for an enabled plugin, secret key never in the file, secret key without a provider, defaults.

Hosted services: the host starts each loaded plugin's hosted services after its Setup and stops them at shutdown; a start or stop that throws or hangs is bounded by a timeout, reported in the plugin's status and does not fail the server; a denied, skipped or safe-mode plugin starts none. TDD: start, stop, throwing service, hanging service, denied plugin.

Review changes:
- Settings file: nested {"plugins":{"<id>":{key:value}}}, host keys reserved, the loader taught. Never write over an existing file that cannot be read or parsed (corrupt, locked, comments, trailing comma stay byte-identical). Cross-process lock and change watcher; test two writers and an external edit.
- Plugin keys are global-only unless the manifest opts into repo scope; secrets never at repo scope. A plain value left under a secret key is ignored and reported without echoing it.
- plugins config set and reset need elevation, like the other plugins changes.
- One host IHostedService runs plugin services: providers first, reverse stop, timeouts, observes later faults, updates status; a failed service leaves the plugin's tools available. Contract calls needing approval are refused from background code.
- Name the audit file and fields (plugin id, key, scope, actor, no secret values); plugin status carries an error list with the id.
- Also here (McpBridge side of unit 3): repositories, resolver, settings-schema.json, core-key contribution, and the channel for tray-clicked actions (request, authentication, policy registration, timeout, server not running).

### Unit 3: Unit 3: Settings, page and policy contribution contracts (repo: AiDevHelpers.Plugins)
Status: done
Review: model=sonnet prompt=0477558e6a70
[high] Required ISettingsContributor breaks every existing plugin -- update McpBridge PluginFixture, Plugins fixtures and test host, PluginSample Notes and NotesReport with the submodule bump. [high] ToolMode Allow=0 and DangerLevel None=0 have no unknown value -- require default mode and danger on policy items; undefined mode reads as Deny, undefined danger as the highest. [high] Policy items have no ownership or loosening rule -- refuse items governing another plugin or core, lowering a tool's danger or loosening its mode. [high] "A loosening repo value is ignored" already passes and SettingSecurity plus choice order is the security order -- drop both. [medium] TightenOnly dropdown with no default or global value accepts any repo choice -- require a default for TightenOnly. [medium] SettingDescriptor already has min, max, group, order, advanced, visibleWhen, reloadable, actions -- leave it unchanged. [medium] Reuse SettingActionKind, no ActionKind. OverrideState, SettingSource and SettingValue are host types: leave them to unit 4. Drop PolicyItemKind unless a second kind exists (Mode, Toggle: pin numbers, Unknown=0). SettingsModelVersion = 1 const in Abstractions, bumped on a breaking change. [medium] Contributor vs manifest: match like CheckTools, new SkipReason and PLG code; throwing or null getters skip that plugin only; schema stays 3; test XSD, reader, duplicate ids and unknown references. [medium] Reject duplicate action ids, refuse Invoke without a handler, Navigate must name a declared page; handler is Task<ActionResult> with a CancellationToken. [medium] Round-trip tests: full PageDescriptor and ActionResult with value equality, unknown enum by name and number. QUESTION: are descriptor titles and descriptions resource keys or literal text?
Commit: 86d52557

Contracts only, in Abstractions (PublicApi baseline, SettingsModelVersion); builds on unit 1's SettingDescriptor and enums. Pure data, JSON serializable, no UI types. Enums have explicit values, values are only added, unknown values read as Unknown. Renderers, renderer registry, presets and profiles are plan F.

- [ ] Failing tests first: every enum value pinned; descriptor JSON round trip with an unknown enum value; a loosening repo value is ignored
- [ ] PageDescriptor (id, title, order, sections), SectionDescriptor (id, title, order, settings); SettingDescriptor gains only what is missing (min, max, group, order, advanced, visibleWhen, reloadable, actions, security order)
- [ ] New enums: OverrideState, SettingSource (with SettingValue; say where they live), PolicyItemKind, ActionKind; use ToolMode, not a PolicyMode
- [ ] ISettingsContributor (required; loader refuses a plugin without it, empty list allowed), ISettingActionHandler (action id to ActionResult: success, message, refresh), IPolicyContributor (id, title, kind, default mode, danger level, governed tools or contracts, scope rule); keep only what is new beyond IToolProvider
- [ ] Manifest declares the same data; every setting and action has a title and description key
- [ ] Update Notes sample and fixtures; docs

Checks that need the validator, analyzers or generator belong to units 6 and 7.

### Unit 4: Unit 4: Host side of the unit 3 contracts (repo: McpBridge)
Status: done
Review: model=sonnet prompt=cc29d42788b6
[high] SettingAction has no danger level or default mode -- decide a rule or add them to the contract and manifest. [high] ApprovalGate refuses a call without a reason -- the host supplies one and a subject naming plugin and action; test the prompt appears. [high] No action IPC -- per-SID pipe like ClientAdmin, client image checked, size cap, cancel, server-not-running and blocked plugin. [high] Actions would bypass PluginTool's limits -- one shared invoker for both. [high] Policy items have no storage or enforcement -- key format, writer, combination with plugin mode (deny wins), contracts, missing entry; repo TightenOnly layer deferred explicitly. [high] Tray is not elevated, global plugin values are admin-only -- write through elevated plugins config set|reset. [high] Resolver must share the plugin's effective-value rules and report ignored values. [medium] InvokeAsync needs the repo of the click; define Customize with no value or corrupt file, and TightenOnly in Set. [medium] List which core ValueKeys are exposed, with kind, scope and validator. [medium] settings-schema.json location, ACL, atomic write; include skipped and denied plugins; readers treat it as untrusted. [medium] Name who resolves title keys; generalize the bool-only SettingValue; cover Reloadable=false. [medium] Slice: 4a resolver, core descriptors and tab model; 4b schema file; 4c policy items; 4d action contract and channel. [medium] Tests: resolver parity, Customize then change global, Reset leaves key absent, core keys pinned as literals, refused actions never run the handler and are audited, timeout, breaker, unknown id, foreign pipe client, item deny enforced. [low] Audit fields and a file the server user can write. QUESTION: does a click count as approval; may an action run when the plugin is denied; is tray UI in this unit?
Commit: d1441b59

Builds on unit 2's PluginSettingsStore (global file in the admin-only plugin store folder, repo file for repo values, no elevation for repo scope).

- [ ] Failing tests first
- [ ] Resolver over the store: per key the effective value, its source, the inherited global value and Inherited or Custom; Customize writes the global value into the repo, Reset removes it; GlobalOnly keys not offered for a repo
- [ ] Existing SettingKeys exposed through the same descriptors with unchanged keys and defaults; SettingsTabModel generalizes to OverrideState plus a typed value
- [ ] Button actions: how a tray click reaches plugin code in the server (IPC, authentication), the same gate as a tool call (category, danger level, policy, ticket for dangerous ones, timeout), audit with plugin id and action id
- [ ] Policy contributor items registered and shown with default approval next to current mode
- [ ] Descriptors written to %ProgramData%\AiDevHelpers\settings-schema.json (versioned)

### Unit 5: Unit 5: Logging in the host (repo: McpBridge)
Status: done
Review: model=sonnet prompt=4d3e7b929102
[high] No MCP log tool is registered -- decide whether this unit adds one or tests through ILogService. [high] Host log factories default to Information -- plugins get their own logger factory with a live level. [high] A failing sink can throw on a plugin thread -- guard IsEnabled, BeginScope, Log and sink creation. [high] Mask raw text before escaping and truncating. [high] Scopes are never written -- capture them as strings. [high] No host secret resolver exists -- record what options.Secrets hands out and mask it; note what bypasses it. [medium] Export file name must not contain the colon; LogFiles and the tray must enumerate plugin folders; add the plugin channel scheme with id validation. [medium] Sink needs a TimeProvider, prune on open and day change, a per-plugin cap, and refusal of reparse points. [medium] logLevel needs a host-side descriptor, level names only, elevation, and OnChanged. [medium] Tests must prove Debug per plugin and live, masking with opaque values across multiline and truncation, non-IO sink failures, day pruning, traversal ids. [low] Reuse existing scope, sink, redactors and change polling; one sink per id; assert nothing on stderr. QUESTION: add an MCP log tool, and do plugin lines stay in the shared mcp log?
Commit: cd75113f

- [ ] Failing tests first: per-plugin level, redaction, rolling, source listing, a failing sink does not throw
- [ ] Per-plugin file log under %ProgramData%\AiDevHelpers\logs\plugins\<plugin id>\ with a fixed channel name, rolling, size capped, pruned on day change too
- [ ] Redactor rules plus exact-value masking of resolved secrets on message, exception and scope
- [ ] plugin:<id> source in LogHelper, tested through the log tool; change LogFiles and LogsViewModel; tray model lists a plugin log
- [ ] Level from plugins.<id>.logLevel (default Information; invalid means Information), read live through the change notification; CLI plugins log-level <id> <level>
- [ ] No plugin stderr sink

### Unit 6: Unit 6: Authoring kit 1: manifest generated from code (repo: AiDevHelpers.Plugins)
Status: done
Review: model=sonnet prompt=3cacbb2b3b01
[high] No attribute for pages, policy items, actions, data entries -- add attributes for each and every SettingDescriptor field; generate GetPages/GetPolicyItems. [high] MSBuild task cannot load net10 assemblies under VS MSBuild -- out-of-process net10 tool invoked by the target. [high] Sample consumes Plugins nupkgs and the release is unit 8 -- migrate Sample against a local prerelease feed; record CI red until the release. [high] Host-provided and required-contract DLLs must be excluded; Common/Library/Contract classification by explicit MSBuild metadata, one host-provided list. [high] PluginVerifier is weak -- require Discover, Verify and Activator.Load on the generated folder with a plugin using every attribute. [medium] Category is always the plugin id (a different one is a build error); SafeTool=None/Allow, DangerousTool=level/Request, neither or both is an error. [medium] Generate only for partial [McpPlugin] classes; tool discovery by [McpServerToolType]; duplicate hand members are diagnosed; other classes stay as they are. [medium] One Version property, suffix stripped, feeds Info and XML. [medium] Opt-in by [McpPlugin]; a non-plugin consumer emits nothing; submodule import uses OutputItemType=Analyzer; stage to obj, clean only that, Inputs/Outputs, skip design-time builds. [medium] Pack becomes zip of the staged folder; remove PluginTestHost blank-hash hack; hand-written ban only in projects with generation on; keep inline test XML and compat zip; parity test before deleting each file. [medium] Repos: Plugins, Sample, McpBridge pointers and build. Tests must compare tool names against McpServerTool.Create, assert every XML field, deterministic output, exclusions, invalid attribute values.
Commit: af68d1e3

Attributes are the source of truth. plugin.xml is XSD-checked XML (no JSON Schema).

- [ ] Failing tests first: output per attribute, hashes match, tool list equals reflection, XSD validates, a hand-written plugin.xml in a source tree is an error
- [ ] Attributes: McpPlugin, ToolCategory, DangerousTool, default mode, Provides, Requires, ConfigSection and keys, Capability; define the category rule and what happens to hand-written implementations
- [ ] Source generator emits Info and GetTools; a post-build MSBuild task emits plugin.xml from a staged folder (host-provided DLLs excluded) that passes PluginVerifier, with per-file hashes, docs (README, CHANGELOG), IDE support, data entries and localization keys
- [ ] Ship through shared props/targets for submodule consumers and analyzers/ plus buildTransitive/ in the nupkg; build-test both
- [ ] Migrate every hand-written plugin.xml (pack script, test host, Sample, fixtures)

Skill, SELF-TEST, translated README and extension points are plan F.

### Unit 7: Unit 7: Authoring kit 2: validator, error codes and analyzers (repo: AiDevHelpers.Plugins)
Status: done
Review: model=sonnet prompt=8a5b9e37e95a
[high] PLG300, 301, 310 each mean two things -- renumber the unreleased SDK codes; test uniqueness. [high] One catalog (code, severity, cause, fix, anchor) matching every emitted literal and SkipReason, incl. McpBridge PLG301; errors.md anchors; helpLinkUri. [high] Validator must run Setup and checks without starting hosted services. [high] Non-optional Requires -- repeatable --provider; without it report not-verified, never a pass or SetupFailed. [high] Setup out of process: result through a file, capture child output, kill the tree on timeout, codes for timeout and crash. [medium] Validate per SupportedIde; accept zip, folder and csproj; host-only codes are not emitted. [medium] Drop missing category and missing reason; defer file-write, undeclared contract calls and ticket reflection; flag new ApprovalTicket instead. [medium] Analyzers live in the Sdk project (submodule and nupkg tested), are hints not enforcement; secret rule is Info; pinned JSON shape and exit codes 0/1/2. [medium] Rules PLG5xx: 500 stdout, 501 tool description, 502 parameter description, 503 Process, 504 Network, 505 new ApprovalTicket, 506 secret prefixes, 520 description over 1024, 521 token estimate, 522 slow Setup, 523 timeout 10 s, 524 crash, 525 provider missing, 526 README/CHANGELOG, 527 build failed.
Commit: 2a60da64

- [ ] List the v1 rules with code, severity and limit; keep existing PLG numbers, catalog pinned by tests; defer rules with nothing to check
- [ ] Every code has a cause, a fix hint and an anchor in docs/errors.md
- [ ] Failing tests first, per rule and per analyzer (positive and negative fixtures)
- [ ] plugins validate <folder|csproj>: new dotnet tool absorbing PluginCheck, JSON output, non-zero on error; schema, declared vs registered tools (Setup out of process with timeout), contracts, capabilities, hashes, token and startup budgets, README and docs rules
- [ ] Analyzers in a netstandard2.0 project (stdout writes, missing description or category, Process/HttpClient/file writes without Capability, ApprovalTicket reflection, undeclared contract calls, secret-looking literals); test that a consumer gets them. No missing-reason analyzer unless plugin tools are excluded from reason injection

### Unit 8: Authoring kit 3: scaffold and AI-facing docs (repos: AiDevHelpers.Plugins, AiDevHelpers.Plugins.Sample)
Status: done
Review: model=sonnet prompt=a36404b25a88
The revised body folds in the read-only Sonnet review of this unit and the user's three decisions (release later as unit 11, GitHub release assets only, third-party author). No further findings.
Commit: 2feff229

- [ ] Failing tests first: scaffold outside any repo with NUGET_PACKAGES set and sources cleared to a locally packed feed plus nuget.org, compiles, validates, passes tests and resolves the expected package versions; removing all tests fails
- [ ] Negative tests for plugins new: non-empty target, invalid or reserved names, path with spaces, unavailable version, nothing left half-written; both --source submodule (local repo as submodule source) and nupkg, IDE project on and off
- [ ] plugins new <Name> --source submodule|nupkg --id-prefix --author plus a dotnet new template from the same files: Common, Core, optional IDE projects, README, CHANGELOG, neutral resx, data rebuild test (delete the data folder, it is recreated), nuget.config, checksum-verified package download script, runsettings TreatNoTestsAsError. Third-party author: no AiDevHelpers license or branding
- [ ] Reusable workflow: plugins-version input, verified download, plugins validate; scaffold CI pins the workflow to a release tag; update or retire new-plugin-repo.ps1
- [ ] Scaffold carries CLAUDE.md, AGENTS.md, llms.txt and a one-page API map; docs check compares analyzer and generator descriptors, targets and SkipReason with errors.md both ways and needs cause, fix and example; diagnostic help links are absolute

No --extends, keygen or signing.

### Unit 9: Authoring kit 4: one-shot dev loop (repos: AiDevHelpers.Plugins, McpBridge)
Status: done
Review: model=sonnet prompt=9d977cf65ea0
[high] Smoke tests live in tests/<Name>.Smoke referencing only Testing (IsTestProject=false, never Core; --smoke overrides); [PluginSmokeTest(Allow, TimeoutSeconds)] static methods taking ISmokeContext; missing or bad signature is coded. [high] Gate: wrap CreateTools results, deny dangerous unless in Allow, ApproveOperation stays false; it is a safety net, not a sandbox. [high] IsError and gate denial fail the test; ExpectErrorAsync for expected errors. [high] Load and smoke in a child process with overall deadline, tree kill, result file, drained output; bound builds. [high] Check ServiceFailures after start and after tests. [medium] Use PluginHost.LoadAll with providers; build once, validate and smoke the same stage; fresh data per test. [medium] New PLG5xx codes; pinned JSON and exit codes 0/1/2. [medium] --host: status and printed full AiDevHelpers.Host.exe plugins dev add/remove with a persistent stage root; runs only dev list. [low] Tests: hanging Setup/call/service, failing background service, allowed dangerous call runs, smoke referencing Core, zip holds no smoke assembly. McpBridge needs only the submodule pointer.
Commit: 96788a7c

- [ ] Failing tests first: failing build, invalid manifest, missing contract or dependency, throwing Setup, tool throws, dangerous call denied and body never ran, zero smoke tests is a coded failure, all green
- [ ] plugins dev <csproj>: build, generate, validate, load through PluginDiscovery, Verifier and Activator from the staged folder, run [PluginSmokeTest] tests with a gate that denies DangerousTool unless a test allows it, JSON summary, non-zero on failure; bound Setup, calls and hosted services with timeouts
- [ ] plugins dev --host only reports status and prints the dev add and remove commands

No skill evals.

### Unit 10: AI author trial and verification
Status: done
Review: model=sonnet prompt=51c6205d31c8
[high] Contract consumer blocked: ship Notes.Contracts package plus Notes zip in the trial feed, fix nuget mapping, document consuming a contract. [high] Document installing the plugins tool, and settings (with a secret example) before the trial; fix stale hand-written plugin.xml text. [high] plugins dev --host must also print plugins enable and remove. [medium] Document contract approvals, testing and --provider. [medium] Trial: separate headless agent with no global/project instructions, folder under F:\scratch, fresh package cache, transcript saved; feed holds all packages; tasks fix exact ids, tools, parameters and keys. [medium] Hidden tests in the Plugins repo trials\ folder outside slnx and template: smoke projects plus an acceptance check of the zip and settings. [medium] Live checks need a wip install and elevation; extend verify-plugins.ps1 and repin; cover CLI round trip, denied plugin, invalid value and log listing in tests first; IDEs only call tools, tray by screenshot.
Commit: 996a05bb

- [ ] Fix acceptance tests for three plugins (one tool; config section and dangerous tool; requires a named contract whose package ships), hidden from the trial
- [ ] Fresh agent in a clean folder outside any repo, given only the README, llms.txt, CLAUDE.md and the kit from a local feed; record files read, attempts and error codes
- [ ] All three pass in a fresh run, at most 2 fix-and-rerun rounds, then ask the user; commit a result table and a regression test per fix
- [ ] In real VS and VS Code bridge instances: settings for a denied plugin survive a tray save and a CLI round trip, an invalid value warns with a code without rewriting the file, the plugin log shows in the Logs page; name the install, dev add and dev remove steps

Lite gate per unit, full gate before any PR.

### Unit 11: Plugins release, Sample CI and cookbook
Status: done
Review: model=sonnet prompt=789c0a07e7ae
The revised body folds in every finding of the unit 11 review and the person's four answers; no open finding.
Commit: ca77e10a

Decisions 2026-12-29: 1.1-alpha stays a prerelease; Sample is promoted to dev and main too; Sample CI alone proves the reusable workflow (no throwaway repo); McpBridge keeps building sample zips from submodule packs.

- [ ] Plugins: version.json 1.1-alpha; release.yml fails (publish true or false) unless the assets are exactly Abstractions, Approvals, Cli, Loader, Sdk, Templates, Testing at one version plus SHA256SUMS; CatalogTests also fails on a catalog code nothing uses
- [ ] Plugins: new-plugin.Tests.ps1 and the scaffold get a release mode that uses only the packages of a folder or release, with no local pack
- [ ] Sample: version only in Directory.Packages.props, with a test that no other file hard-codes it (the reusable workflow ref must match); compiled cookbook samples (hosted service, secret setting, settings page, contract) built and tested by Sample CI
- [ ] Push the branches (submodules first), dry run release.yml publish=false on the branch, then pass the release-mode test, the Sdk and Templates install and the cookbook against that artifact; fix any API gap now
- [ ] Only then move PublicAPI Unshipped to Shipped
- [ ] Outward steps in order, asking before each: merge and push wip, green CI, PR Plugins to dev, PR to main, release.yml publish=true from main (the ask names ref, SHA, expected version and assets). Never retag or delete a release; fix forward with a new version
- [ ] Read the version from the published assets, re-verify them (names, one version, SHA256SUMS, install), pin Sample and the workflow ref to it, keep the pinned Plugins commit reachable
- [ ] Sample CI green calling the reusable workflow at the release tag; then ask before Sample PRs to dev and main; bump McpBridge submodule pointers
