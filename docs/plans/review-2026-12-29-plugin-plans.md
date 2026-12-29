# Review of plugin plans B, F, G, H, I, C, D (2026-12-29)

Read-only Sonnet reviews, verbatim. Not yet folded into the plans; the plans are still drafts.

## Decisions (user, 2026-12-29)
These override the plan texts.

- Host features no unit builds (longer tool timeouts and progress, a shared-process library, model and elevation access, a per-call audit log, shipping built-ins in the installer) get a new host readiness plan before B.
- First-party plugins live in one AiDevHelpers.Plugins.BuiltIn repo, a folder per helper.
- A helper moved to a plugin is deleted from core at once; no switch or fallback, roll back by reverting.
- Third-party plugins are deferred; distribution and routing stay first-party only.

## Plans B and H

### B Unit 1
[high] The contract gaps are already visible: a plugin tool's category must equal the plugin id (`PluginActivator.CheckTools`), plugins load only in the Http host, calls are capped at 2 min and 200k characters, and there is no model access or `AiDevHelpers.Common`. -- List these in unit 1 and decide each one before units 3 and 4, with failing tests.
[high] It says Container and WSL are folders in `AiDevHelpers.Plugins.BuiltIn` with the old core code kept for one release (plan A items 16 and 17), but units 3 and 4 make separate repos and delete the core code. Keeping both would also skip the plugin with ToolNameTaken. -- Pick one layout and one retirement rule; if the old code stays, define how the policy item switches between core and plugin.
[medium] "Re-read design.md and release a new package" predates plan E, which creates `docs/design.md` and adds the release step. -- Read gaps from McpBridge `docs/plugins-design.md` and `plugins-spike-findings.md`, and use E unit 7's release step, with approval for the merge to main.
QUESTION: Separate repos per helper (header, units 3 and 4), or folders in a BuiltIn repo (plan A item 17)?
QUESTION: Delete the core Container and WSL code now, or keep it for one release (plan A item 16)?
### B Unit 2
[high] A plugin with no policy entry is denied, so a fresh install loses the tools too; seeding is not only upgrade compatibility. -- Have the installer seed the policy item for built-ins, and keep only the upgrade value as the user question.
[high] The `containers-wsl` category policy will not apply to a plugin (its category is its id), so a user's deny or request is silently loosened. -- Ask about copying the category mode to both plugin ids (never looser), and decide what happens to the then-empty category in `ToolPolicy`, `PolicyWriter` and the tray.
[high] `skills.wslTools=false` cannot become a config key, because registered tools must exactly match the manifest, so the plugin cannot withhold `wsl`. -- Map it to a policy deny, or drop it.
[medium] The same toggle also registers `SkillTools` (planning category, stays in core). -- Say which toggle gates `SkillTools` after `skills.wslTools` goes away.
QUESTION: Should an existing `containers-wsl` deny or request carry to the new plugin ids?
### B Unit 3
[high] Nothing ships built-in plugins: `scripts/build-package.ps1` publishes no `Plugins` folder beside the Http host. -- Add an explicit unit for installer and updater packaging, the admin-only ACL, policy seeding and an installed-build test.
[high] Plugins load only in the Http host, so removing `ContainerTools` from MCP.Core drops `container` from stdio servers. -- Ask, or keep the core registration for stdio.
[high] `container exec` allows 600 s but plugin calls time out at 120 s, and three timeouts block the whole plugin until restart. -- Add a per-tool timeout declaration (or a higher host limit for built-ins) and cap log output below 200k; test both.
[high] `ContainerService` needs `AiDevHelpers.Common.Processes` and MCP.Core strings, neither available to a separate plugin repo. -- Decide whether to publish a process package or copy the code into the plugin, and move the resx strings with it.
[medium] The text still says `plugin.json` and category `containers-wsl`, and ignores plan E (generated `plugin.xml`, required `ISettingsContributor`, no `IPluginContext.Configuration`). Self-test output moved to F, so `SelfTestTools`, `SelfTestCoverageTests` and CI lose the helper's self-test. -- Rewrite to E's shape and say where the self-test lives until F.
QUESTION: May the run create the public GitHub repos AiDevHelpers.Plugins.Container and .Wsl? This is hard to undo.
### B Unit 4
[high] `wsl do` uses `ModelServerClient` through `WslActionPlanner`, and `model/1` is not built until plan G, after B. -- Add a small host-provided model contract in unit 1, keep `do` in core, or move the WSL migration after G.
[high] `wsl run` (600 s) and `do` package installs would be cut off at the 120 s plugin timeout, possibly mid-`apt`. -- Require unit 3's timeout fix first, and test that a long command completes.
[low] "Keep what core needs from WSL code as an interface" is stale: only `WslTools` and `WslActionPlanner` use `WslHelper`. -- Drop it.
QUESTION: If `do` cannot reach a model from a plugin, may it wait for plan G or be removed?
### B Unit 5
[high] "Categories identical to the golden snapshot" cannot pass, since plugin categories are the plugin ids, and the snapshot test reflects core tools only. -- List the allowed differences and add a snapshot test that loads both built-ins, covering level, schema and standalone-only.
[medium] `container` and `wsl` are hardcoded in `ToolsetRouting.StandaloneOnlyTools`; nothing says whether the host keeps plugin tool names. -- Keep it and pin with a test that IDE toolsets still refuse the plugin tools, or move it to the manifest.
[medium] The checks omit the long-running command, the stdio host, and upgrade over an existing policy file. -- Add all three.
### H Unit 1
[high] The reserved `[ExtensionPoint]`, `[Extends]` and manifest elements do not exist in Abstractions or `plugin.xsd`, the file is `plugin.xml` not `plugin.json`, and plan E moved their generation to F. -- Make this unit (after F's output work) add the attributes, XSD, a schema version bump and the reader.
[high] "Others can extend" conflicts with plan A: v1 loads first-party plugins only, and third-party code runs out of process from plan I, which comes after H. -- State that H contributors are first-party only, or move third-party contribution to I.
[high] A veto validator that throws or times out is skipped unless the point is "required", so writes it should block go through; denied contributors are skipped too. -- Say which points are required, and fail closed for validators under `fileedit.strict`.
[medium] "request" mode for a contributor is undefined, since contributors are not tools. -- Define when it prompts (once per host operation, naming both plugins) or allow only allow and deny.
QUESTION: When a validator crashes or times out, should the edit be blocked or go through?
### H Unit 2
[high] As a plugin, `file_edit` is denied without a policy entry, absent from stdio, and recategorized from `files` to its plugin id; "essential" (G unit 6) assumes release-signed built-ins, but plan A replaced that with folder trust. The repo rule requires `file_edit`. -- Add policy seeding and migration, stdio behavior and a fallback to core, and fix the essential definition first.
[high] Stale: the plan/confirm plan is done and archived, `ToolsetFileEditMapper` is called only by tests (IDE routing is `IIdeEditRouter`/`IIdeEditApplier` inside `FileEditService`), and `file_edit` is level None, so "[DangerousOperation] at today's level" means nothing. -- Rewrite against current code and choose the contract's level explicitly.
[high] The IDE path applies an `EditOperation`, not final content, so validators and formatters cannot see or rewrite what a .NET file will become. -- Compute the new content first and define how the IDE applies it, with tests on the IDE path.
[high] Core code still depends on what moves: `PlanTools` reads `codeWork.difficultModelType`, the host has `file_edit` root and allow-list special cases, and CodeWork needs the code index although D unit 12 says no `codeindex/1` contract is built. -- Add an audit step that names a contract or keeps-in-core decision for each, including the secret redaction service the reads need.
[medium] This unit is two repos, a new read tool family and three extension points, and `code_work continue`'s 120 s draft timeout equals the plugin call limit. -- Split FileEdit move, read side and CodeWork into separate units, and fix the timeout.
QUESTION: Is the code index exposed to CodeWork through a new contract (reversing D unit 12's decision), or does CodeWork stay in core?
### H Unit 3
[high] `op` collides with the existing `editAction`, where `delete` removes text and `rename` renames an identifier, while here they delete or move files. -- Use distinct names (for example `delete_file`, `move_file`) and test that old calls behave the same.
[high] File delete is "dangerous, ticketed" inside `file_edit`, a level None tool; a plugin descriptor has one level and cannot raise it per action. -- Put file delete and move in a separate dangerous tool, or add per-action levels to the contract first.
[high] All-or-nothing batches cannot be undone by content backups alone (create, move, copy, IDE-applied edits with open buffers). -- Define an inverse per operation and the behavior when rollback itself fails; test with a failure after each op type.
[medium] Ambiguous selector matches, what `expectedHash` covers (file or part), and root confinement for both ends of move and copy (including links) are unspecified. -- Refuse ambiguous selectors, hash the whole file and confine both paths, with tests.
### H Unit 4
[high] The snapshot diff "allowing only the new file_* tools" cannot pass: `file_edit`, `code_work_*` and `fix_code` change category, and `file_edit`'s schema and description change. -- List the expected differences.
[medium] "code_work on a third-party model provider" contradicts the first-party-only loading rule and `model/1` has no second provider here. -- Say it means a non-default model backend, or move it to plan I.
[medium] Verification skips upgrade over an existing policy file, stdio, `.cs` edits through the IDE with validators active, and batch rollback in a real IDE. -- Add them.
[low] "Update the Author plugin guidance" depends on plan F's Author plugin, and llms.txt on E unit 7. -- Name both as prerequisites.

Scope of check: read-only, nothing edited or built. Sources were the worktree and the submodules under `F:\source\McpBridge\external\`. Plans F, G, I and D were only searched, not fully read.

## Plans F

### F Unit 1
[high] Later units need contracts that no unit adds (`IHealthCheck`, `IDiagnosticsContributor`, filter and instruction registration on `IPluginContext`, preset descriptors and renderer registry moved from E). The Skill, SELF-TEST, translated README and extension-point generator output also has no Plugins-repo unit; the "Moved here" line under unit 8 builds nothing. Add them here or in new units.
[high] `plugin.xsd` is strict and E only takes it to schema version 3, so instruction files cannot be declared. Add a next schema version with XSD, reader, generator, hashes and pack changes.
[medium] The header says only units 6 and 7 are v1 and 1-5 and 8-10 wait for the dogfood release, yet the plan runs them in number order without pausing. Split F into a v1 plan (6, 7 and their contracts) and a later plan.
QUESTION: Should F be split so units 6 and 7 ship in v1 and the rest is re-checked after dogfooding?
### F Unit 2
[high] `IContextSegmentSource` is only an "unavailable" stub for the code segment index, so `build_adaptive_context` cannot show plugin instructions; the only injection today is inside the `ContextCleanFilter` intercept. Name a real injection point that does not depend on `intercepts.contextClean`.
[high] `AiDevHelpers.AgentHelpers.Skills`, `ISkillProvider`, skill layers and `skill_explain` do not exist, and `skill_get` already exists for the embedded make-plan and implement-plan skills. Move skill interception to its own unit or plan, and extend `skill_get` rather than add a second meaning.
[medium] Plugins load only in the Http host, which has no working folder of its own. Define it as the chat's current folder or locked repo, inject nothing when unknown, and test two chats in different repos.
[medium] G unit 3 also builds the instruction, skill and injection path. Decide which plan owns it so it is built once.
### F Unit 3
[high] The current intercepts rewrite arguments before the tool runs, outside `CallToolStages`, and telemetry wraps exceptions. A "result rewrite, hint then name" contract cannot express them or keep clean-before-draft order; define before and after hooks with fixed core order.
[high] A plugin filter running after the approval stage could change arguments the person already approved. Forbid plugin argument rewrites (or run them before policy and approval), and test it.
[high] Plan A deferred R3 (refuse and audit an unknown tool name) to this unit and the text omits it; `ToolClassification.LevelOf` still returns None for unknown names. Add it with a test.
[medium] Filters are timed but not bounded, so a hung filter blocks every call. Add a timeout that skips the filter.
[medium] A filter would see every tool's arguments and results, including secret-bearing ones. Require declared target tools or a capability, shown in the trust review.
### F Unit 4
[high] A separate `AiDevHelpers.Plugins.Dogfood` repo contradicts plan A item 17 and plan B, which put first-party plugins together in `AiDevHelpers.Plugins.BuiltIn` (not yet a submodule). It also means creating a public GitHub repo, which needs the user's yes.
[high] The log file name comes from a plugin id passed by the caller. Validate it against the plugin id pattern and discovered plugins so it cannot write outside `~/.claude/docs`.
[medium] A plugin cannot tell which repo is "the plugin's own repo". Define the detection (for example a plugin project with that id under the call's repo) and lock appends across processes.
[medium] No step packages the helper as a release-signed built-in in the installer (same for unit 5). Add it, or plan A's loader will never load it outside a dev folder.
QUESTION: Dogfood and Author as their own public repos, or folders in Plugins.BuiltIn?
### F Unit 5
[high] `plugin_validate`, `plugin_pack` and `plugin_dev` build and run the repo's code (MSBuild targets, `Setup`, tests), so "read only" and Low are wrong. Mark them High so they always ask.
[high] Plugin tool calls time out after 2 minutes, and three timeouts block the plugin until restart (`PluginHosting`). Run `plugin_dev` and pack as background runs with a status tool.
[medium] The GitHub repo or submodule step has no tool name, inputs or test. Name it (High) or leave it to `new-plugin-repo.ps1`.
[medium] Plugins load only in the Http host, so stdio clients get neither the Author tools nor the guidance. State this and test that unit 10's client uses Http.
### F Unit 6
[high] The manifest carries only tool names; E's schema 3 adds category, danger and capabilities but not descriptions, and E's analyzers run at build time only. So the pre-enable review cannot show descriptions or "what the code actually uses" without loading code; add descriptions to the manifest and drop the mismatch analysis or record it at pack time.
[high] `plugins diagnose`, `health`, `self-test` and `support-bundle` need live server state, but the Host CLI never loads plugins. Specify an authenticated channel to the Http server and what each command returns when it is down.
[high] `self_test_run_all` today runs `dotnet test` on a repo root, and nothing executes markdown self-test checks. Define the check format and executor, or keep self-test runs out of F.
[medium] The unit holds diagnostics, review, debugging, health scheduling, support bundle and self-test, and reads plan C and I data that will not exist. Split it, keeping only diagnose and review for v1.
[medium] The support bundle tool writes a zip to a folder, so it is not read-only. Make it a Low write tool.
### F Unit 7
[high] The tray is not elevated, but the trust store is admin-only and the tray pipe only writes policy and the VS edition. Specify how the trust step, manual add and remove write (elevated CLI with confirmation or a new checked pipe message).
[high] Manual add from a folder or zip contradicts plan A R2: third-party install is refused until plan I. Remove it from F or limit it to release-signed packages.
[high] `/healthz` omits default modes and `PolicyViewModel.ShowServer` treats a missing entry as "allow", so an untouched (denied) plugin would show as allow. Default plugin rows to deny and test it; seeding deny entries is then unnecessary.
[high] `PolicyWriter` stores only allow, request or deny per built-in category or plugin id, so per-feature toggles and presets over other item ids cannot be saved. Define the policy file format and writer change, or cut presets and feature items from v1.
[medium] This v1 unit links to unit 8's settings editor, which is post-dogfood. Ship config values read-only with `plugins config` as the editor.
QUESTION: Are policy presets needed in v1, or do they move after dogfooding?
### F Unit 8
[high] The text still cites "plan E unit 3" for the renderer registry and profile export and import, which E moved here. No step builds the registry, profile service or `settings export/import` CLI; add them as their own unit.
[high] Refine, eval, revert, document layers, self-test editing and offline mode have no backend in any F unit. Remove those sections or add units that build them first.
[high] E makes `plugins config set/reset` need elevation, so the unelevated tray has no way to write global settings. Define the write path before building the tab.
[medium] Gallery, "Remove plugin" cleanup and Restore come from plan C, and its Remove differs from unit 7's (never deletes config). Leave them to C.
QUESTION: May the tray save plugin settings through the Host without a UAC prompt, while the CLI needs elevation?
### F Unit 9
[high] The Visual Studio extension is net48 and ConfigHelper is net10.0, so it cannot reuse `SettingsWriter`. Multi-target a small writer library or port it and hold it to the shared fixtures.
[high] The bridge pipe is one-way: the IDE is the server and MCP connects to it, so a button click has no route to the MCP server. Add an authenticated IDE-to-server request channel with its own tests, or leave buttons out of the IDE pages.
[medium] IDE writers bypass E's cross-process lock and audit rules. Require both to take the same lock, refuse to overwrite an unparseable file, and never write secrets or keys not opted into repo scope.
### F Unit 10
[high] It verifies the upgrade summary, install from file and uninstall defaults, which F does not build (plan C). Move those checks to C.
[medium] There is no pass bar or round limit. Reuse E's answer: hidden acceptance tests fixed beforehand, at most 2 fix-and-rerun rounds, then ask.
[medium] The injection check through `build_adaptive_context` cannot pass while it reports unavailable (see unit 2). Verify against the injection point chosen there.

## Plans G and I

### G Unit 1
[high] "Every call and every write/delete/execute/model call leaves an audit record" assumes an audit log. McpBridge has none and no unit in G, I or elsewhere builds one, though plan A deferred plugin-naming audit to plan I -- add an audit-log unit (sink, fields, plugin id, ACL, rotation) before anything relies on it.
[high] "Keep the old core code for one release" cannot work with "tool names identical": the loader refuses a plugin tool whose name core already registers (IsToolNameTaken), and units 7 and 8 say move out of core -- define the switch (core registration skipped when the plugin is loaded, or delete at once).
[medium] The hand-made classification omits PlanTools, SkillTools, TimerTools, ScriptRun/ScriptHelper tools, RepoSetupTools, ToolInstallTools, SessionTools, DiffSummarize, Semantic and Completion tools -- generate it from the registry and fail a test on any unclassified tool.
[medium] Events (unit 5) and much of units 2 and 4 name no first-party consumer, against this unit's "no consumer stays a design note" -- name each consumer or cut it.
QUESTION: Keep old core copies for one release (plan A item 16), or delete them when each plugin ships?
### G Unit 2
[high] Far too large: contracts for 100+ tools, resolver, open IDE kinds, hello handshake in two extensions, analyzer, conformance suite and FakeIde -- split into resolver/registry, one unit per contract area, and handshake/conformance.
[high] The VS and VS Code extension code, IdeInstanceRouter and RepoConfig live in external/IdeHelpers, which is not in the unit's repos -- add it and order the submodule work.
[medium] The preferred IDE file is now <solution>\.aidevhelpers\settings.json; .claude/aidevhelpers.json is only the legacy read -- resolve and write through RepoConfig.
[medium] Hard-coded kinds are far wider than the three classes named (IdePreference.KnownIdes, IdeSwitchCloser, ExtensionInstallCoordinator, PackageUpdateCoordinator, IdeEditApplier, DebugElevationGuard, BookmarkTools, McpServiceCollectionExtensions and others) -- list them all, or the build-test grep cannot go green.
### G Unit 3
[high] It builds on things that do not exist: there is no AiDevHelpers.AgentHelpers.Skills project and no skill interception (plan F unit 2 is instruction files only), and skill_get serves two embedded skills with no per-caller format -- add a skill-delivery unit or drop skills here.
[medium] IContextSegmentSource is a single registration, only ever "unavailable", returning strings with no priority, budget or origin -- specify the new multi-source contract and its composer, or defer segments until an index exists.
[medium] Plan F unit 2 already injects plugin instructions and forbids overriding core or another plugin's, while this unit adds replace/suppress -- state that G changes that rule, or drop inject-replace.
QUESTION: May a plugin ever replace or suppress core instructions?
### G Unit 4
[high] A loopback URL does not mean local: Ollama cloud models and a local router can forward off the machine -- local-only needs an allow-list of verified-local models/backends and fails closed on unknown ones.
[high] The core guard cannot check DNS or redirects when the provider plugin opens the socket -- make core own the HTTP transport for local-only calls (literal loopback IP as LocalModelTriage does, no redirects, no proxy).
[high] Moving ModelServerHelper into a plugin breaks core callers when it is denied or absent; the list misses semantic embeddings, Session/DevLoop distillers, the draft interceptor, PlanTools, SourceControlTools, the health service, the tray and the WSL plugin -- keep the client and guard in core with providers as plugins, and add an embed operation.
[medium] Data class rests on the caller plus the secret scanner, and existing calls carry none -- define the default (sensitive or internal) and a per-caller table with tests.
[medium] Guard, contract, config migration, tools move and tray indicator are too much for one unit -- split guard from the plugin move.
QUESTION: Under local-only, is "localhost" plus a locally pulled model enough, or must the person list trusted endpoints?
### G Unit 5
[medium] Plugin instances are shared by all sessions in the Http host, so events need session/solution/instance ids and scoping rules -- build on EventSubscriptions and the bridge EventHub and test two sessions.
[medium] Tool-call before/after events duplicate the plan F filters -- drop them or state how they differ, including whether arguments and results (sensitive) are delivered.
QUESTION: Which plugin consumes events? If none, should this unit be deferred?
### G Unit 6
[high] Safe mode already exists (Plugins:SafeMode, SkipReason.SafeMode) and loads no plugin at all, which is this unit's --no-plugins -- specify the rename, config keys and test changes.
[high] "Built-ins signed by the release key" has nothing to verify (key signing is plan C, after G), and file_edit is not a plugin until plan H -- move this after C and H, or define essential by the BuiltIn folder plus manifest hash.
[medium] file_edit loading despite deny overrides the admin's policy -- say whether its calls still prompt or are read-only.
QUESTION: May safe mode load a plugin the person set to deny?
### G Unit 7
[high] It requires elevation/1 and a terminal contract, both plan D, which runs after G. Today gate_run uses the ScriptHelper broker through ProcessElevRunner -- give plugins a host broker service, or move this unit after D.
[high] Plugin calls are cut off at 2 minutes (PluginHosting.CallTimeout) and a full gate runs longer -- add a declared long-running/progress mechanism first.
[medium] GateTools also depends on PackageHelper and PackageTools.SharedHttp, SourceControlHelper.RuleGuard and Common.RepoRules, and SelfTestTools lists GateHelper -- decide what is shared, moved or referenced, and whether package_check moves.
[medium] A new Plugins.Gate repo contradicts unit 1 and plan A item 17 (folder in Plugins.BuiltIn) -- use src/Gate there.
[medium] gate_run is [SafeTool] today although it runs repo commands, and "identical behavior" conflicts with adding tickets, while plugin tools default to deny -- decide its level and the upgrade behaviour.
QUESTION: Should gate_run start prompting once it is a plugin?
### G Unit 8
[high] Too large, and "one unit per area" is never written out: 111+ tools plus launchers, debugger, Standalone/Roslyn and five plugins -- write the units, with homes for Output, Snippet, Extension, TestHost, Bookmark and ide/ui.
[high] Code that stays outside uses moved classes: TestingTools and MethodTestRunner (IdeTools, IdeTestRunService), IdeEditApplier (IdeInstanceLifecycle), the OpenSolution project (DevenvLauncher), and the call filter (ExtensionTools.ApprovalSubjectFor) -- add seams for each before moving.
[high] The plugin API has no progress or request context (IdeTools uses ProgressReporter), calls stop at 2 minutes and only 4 run at once per plugin -- extend the host API first, or builds, tests and debug waits break.
[medium] ProjectTools are .NET project tools that unit 1 assigns to plan D unit 9, and IDE launching needs elevation/1 from plan D -- leave ProjectTools to D and launching behind a core service.
[medium] New repos contradict item 17 (folders in BuiltIn), and moved tools fall under plugin-id policy that defaults to deny, so all IDE tools vanish on upgrade unless seeded.
QUESTION: On upgrade, should the IDE plugins be seeded to match today's category modes, or need explicit enabling?
### G Unit 9
[high] Contract suites for elevation/1 and secrets/1 cannot be written: those contracts arrive in plan D -- move them to D.
[medium] Nothing here lists the tests or steps for events or injection replacement, and the sample providers are not named as units -- list each sample provider and its pass check, or cut to the contracts that have consumers.
### I Unit 1
[high] Far too large (router, McpAdapter, mapping format, passthrough, trust, tray, audit, trace, doctor, analyzer) -- split at least into router, adapter plus trust, audit/trace, doctor/tray, and passthrough.
[high] It assumes a per-call audit record that does not exist, and "calls recorded as not observed" is impossible because direct external calls never reach the host -- add the audit-log unit, record only route enable/disable for passthrough, and drop "out-of-band write detection" unless a mechanism is named.
[high] Repo-file routes override global ones, so a cloned repo can redirect file editing or model calls, and they bypass the admin-only contract bindings in PluginStore -- keep routes in the admin store, or let a repo only reset to builtin.
[high] The out-of-process adapter for third-party plugins (plan A R1/R2, spike check 9; unit 2 verifies it) is built by no unit, and McpAdapter's secrets/1 credentials come from plan D, which runs after I -- add the unit or remove the check, and use E's host-side secret resolver.
[medium] Mapped writes done by an external server skip .aidevhelpers backups and WorkspacePathGuard, and fallback: builtin can apply a write twice -- enforce path checks and backups in the router, and fall back only when the request was never sent.
QUESTION: May a repo file set routes at all?
QUESTION: Keep unsupervised passthrough? The client must register that server itself and can call its write tools, so it is only injected advice.
QUESTION: Does I have to deliver out-of-process third-party plugins?
### I Unit 2
[medium] The end-to-end needs a fake external MCP server, a read-only family with no mapping and a real client registration, none specified -- name them, plus setup and cleanup of routes and injected guidance.
[medium] "Flags a client-side editing tool" requires reading each client's config, which is not designed -- name the files read (Claude, VS, VS Code) and test each, or cut the check.
[low] "Offline mode" (plan A item 31) is not implemented (no network.mode in source) and unit 1 depends on it -- assign it to a unit or remove the offline clauses and tests.

Basis: read-only review of source in F:\source\McpBridge-wt\archive-plugin-system, including its submodules. Nothing was built or run. The Ollama cloud-model forwarding point comes from general knowledge, not from this repo.

## Plans C and D

### C Unit 1
[high] The gallery format (NuGet v3 or custom index) is still open and the text specifies both, and no unit creates, signs or publishes the official gallery the client hard-codes -- decide the format first and add a unit for gallery hosting and publishing.
[high] The custom index's `revoked` list is unsigned and comes from any added feed, so a third-party or tampered feed could revoke any key or hash, first-party included -- honor only a signed, sequenced official list, and limit a feed's revocations to its own publishers.
[medium] "Reusing GitHubReleaseClient patterns" hides that it skips prereleases and matches only `AiDevHelpers-package-<version>.zip`, while Plugins releases are alpha prereleases -- specify the plugin asset, tag and prerelease rules and a release step that needs the user's merge to main.
QUESTION: NuGet v3 feeds or a custom Ed25519 index?
QUESTION: Where is the official gallery hosted, and who may publish to it?
### C Unit 2
[high] Third-party install, tiers and Verified publishers assume an out-of-process sandboxed runner (items 10 and 34, resolution R2: refused until it passes spike check 9), but plan I builds only an MCP routing adapter with no sandbox -- add that runner as a unit before C, or cut C to release-key plugins.
[medium] Publisher binding and `plugin.xml.sig` verification already exist (`Updates/PluginSignature.cs`, `PluginStoreData.PublisherKeys`, `plugins publisher <id> <key>`) -- extend these instead of a second trust store, and keep only signing tools, rotation, revocation and replay.
[medium] The unit depends on the item 29a SKILL scanner in an `AgentHelpers.Skills` library that does not exist and that no plan I read clearly builds -- build the scanner here or name the plan F unit that does.
[medium] "The official key is built in" conflicts with the 2026-12-25 decision that built-ins use folder-only trust with no signed list or reserved ids -- state whether built-ins need signatures now and add the reserved-id list if ids are to be reserved.
QUESTION: Should v1 distribution be first-party only, with third-party install deferred?
### C Unit 3
[high] A host update applies with an empty keep list (`StagedUpdateInstaller`), deleting every file under the install folder that is not in the package, including gallery plugins and `_packages` -- put installed plugins and kept zips in an admin-only ProgramData folder.
[high] The tray pipe accepts any authenticated user, so pipe install verbs would let an unelevated agent install, trust and seed a plugin with no UAC -- require a person's approval bound to id, hash and publisher before any write, and test a direct pipe call.
[high] The paths are stale: plugin data lives in `%LOCALAPPDATA%\AiDevHelpers\Plugins` (per user), which a LocalSystem service cannot resolve for purge, size or restore -- do data purge in the user session and keep only program files and trust in ProgramData.
[medium] Rollback on load failure or crash loop and revocation deny need load status and a restart, but the Host never loads plugins and no channel is defined, in a unit already too large -- define status from MCP.Http (healthz) and the restart rule, and split into install, update and remove units.
QUESTION: Does an applied plugin update restart MCP.Http (dropping sessions) or wait for the next restart?
### C Unit 4
[high] Adding a gallery source is an ordinary tray action with no stated storage or protection, so an agent could add its own feed -- store sources in the admin-only store and require elevation or approval to add one.
[medium] Rollback is specified here but needs install-service verbs, audit and CLI that unit 3 does not list -- move the logic and its tests to unit 3 and keep only the buttons here.
[medium] Testing is view-model only and plan C has no verification unit -- add an end-to-end unit (real tray, signed test feed, bad signature, revoke, rollback, host update keeps plugins).
### C Unit 5
[high] The installer and `build-package.ps1` ship no plugins today, yet plan B removes core container and WSL tools long before this unit -- move the built-in payload into plan B (or a unit before it).
[high] A host update mirrors the package, so a built-in the user omitted is re-added and any installer-only selection is lost -- persist the selection as policy or state instead of omitting files, and test an update after omission.
[medium] "Built from the plugin submodules, signed with the release key" is stale: no `Plugins.BuiltIn` repo or submodule exists (deferred) and built-ins use folder trust -- name the source repo, build step and pinned commit.
[medium] `plugins list --json` already lists local plugins only, and an elevated installer calling it would fetch network data while elevated -- add a separate gallery-list verb with a timeout and offline result, and test it.
QUESTION: Should omitting a built-in remove its files or only leave it denied?
### D Unit 1
[high] Every unit keeps the old core code for a release with identical tool names, but the registry refuses a plugin whose tool name is built in (`RejectedBuiltInName`) -- add a handover switch so core skips registering when the plugin is enabled, with rollback tests, and a later unit that deletes the old code.
[high] Plugin tools are re-categorized under the plugin id (`ToolRegistry.Register`), so existing category modes such as deny are silently lost and the golden snapshot cannot match -- let first-party plugins keep the core category, or migrate policy after asking.
[high] Plugins get only logging, settings, localization, HTTP, approval and events, plus default limits of 2 minutes per call, 200k characters, 4 concurrent calls and 1 s/3 s startup, which these tools (session, progress, `GitHubService`, `AiDevHelpers.Common`, builds, gates) cannot live with -- add a unit first that provides the host services, a shared library home and per-tool limits.
[high] Moving LogHelper takes the `Redactor` and log sources that plan E unit 4 uses in the host, and Errors needs a log contract this unit never defines -- keep LogHelper's redaction and sources in core and move only the MCP tools, or define the contract here.
QUESTION: One `Plugins.BuiltIn` folder per helper (item 17) or a new public repo per helper, as the title and unit texts say (hard to undo)?
### D Unit 2
[medium] The unit mentions only git writes, but `SourceControlTools` also has `gh_*`, cleanup, PR and CI tools, and core (Gate, DiffSummarize, RepoSetup, IDE switch closer, self-test) uses the helper -- list every tool and define what core consumers keep.
QUESTION: Do git and gh writes, with their plan/confirm tokens, move to the plugin or stay in core?
### D Unit 3
[medium] The cleaner hooks only `build_adaptive_context` and is wired into core DI and `SavingsLedger`/instruction code paths, so "other consumers use an optional contract" is unspecified -- name the contract, its consumers and the filter order.
QUESTION: Map the existing `intercepts.contextClean` setting to the plugin config, or drop it?
### D Unit 4
[high] Plans G (IDE launch, Gate) and earlier require `elevation/1`, which is only built here, after them -- move the contract (or this unit) before G.
[high] The listed contract (run, verify, scan, launch IDE) misses apply, open solution, visible run, tool and workload install that `IElevRunner` and siblings provide today -- enumerate all operations with their danger levels before extraction.
[medium] "Any trusted publisher may provide the contract" conflicts with resolution R2 (in-process providers are release-key only) -- restrict to first-party until an out-of-process tier exists.
[medium] `ScriptRunTools` is assigned here and again in units 6 and 11, and `ScriptRunService` needs the terminal probe -- decide TerminalControl before this unit and give each class one owner.
### D Unit 5
[high] `SecretUseRunner`, `SecretUseAuthorizer` and the scrubber run inside the elevated broker, so moving them into an in-process plugin moves secret release out of the boundary -- leave them in ScriptHelper and move only the MCP tool and contract client.
[medium] The `secret_run` tool (`SecretRunTools` in MCP.Core) is not listed -- add it, and drop `SecretPromptHost` from the move since the prompt stays a host UI.
[low] The `SecretScanner` question is settled by references (CodeIndexHelper and ScriptHelper both need it) -- keep it in core and remove the question.
### D Unit 6
[medium] `ManagedProcessRegistry` and the probe are also used by the test runners, IDE lifecycle, tool install and terminal session tools, which the unit does not mention -- if split, define the core interface and the no-plugin behavior for each.
QUESTION: Keep TerminalControl in core, or split it into interface and plugin?
### D Unit 7
[high] Format on save applies a ticketed edit from an event handler, but plan E refuses approval-needing contract calls from background code -- define an explicit allow-mode rule for this path or drop format on save.
[medium] It is a new public repo offered by the gallery and installer, both finished in plan C earlier, with no release, signing or gallery-entry step -- add those steps with user approval.
### D Unit 8
[high] The C# selector needs the code index read interface that unit 12 creates later -- do unit 12 first (plan H's CodeWork move needs it too).
[medium] Redaction by `ConfigRedactor` and the secret scanner would require the plugin to reference host libraries -- apply redaction in the host or in the file_get pipeline, and test that a contributor cannot bypass it.
### D Unit 9
[medium] The tool list omits `package_update_plan` and `package_update_confirm` (and their VS apply path) -- generate the list from the golden snapshot and include them.
[medium] ProjectHelper depends on the `IdeHelpers.Dotnet` submodule and core coordinators (`PackageUpdateCoordinator`, plan ownership) -- decide where each lives before moving.
### D Unit 10
[medium] ErrorHelper references LogHelper directly and no log contract exists, so "requires its log contract" cannot be built -- resolve with unit 1's decision and test the absent-provider case.
### D Unit 11
[medium] `SavingsLedger` is written by core code as well as the token tools, and the session tools read core state, so they cannot move as they are -- keep the ledger in core behind a small interface.
[medium] `extension_add` and `extension_workspace_setup` already move with plan G unit 8, and `repo_setup` needs the elevation scanner and GitHub service -- remove the "if" and declare those requirements.
### D Unit 12
[high] This seam must exist before plan H moves CodeWork out of core, or CodeWork cannot leave -- move this unit before plan H.
### D Unit 13
[low] "Whatever feedback asks for" is not buildable or testable -- remove the unit or plan items when the feedback exists.
### D Unit 14
[high] A first stable release is irreversible and needs a merge to main, and no step covers approval, the version bump, the license check or recovery from a bad release -- add those, with approval per release.
[medium] No unit verifies the migrations in real IDEs, a fresh install or an upgrade from the pre-migration version with existing policy and settings -- add a verification unit before the release.
[medium] Plan A review found the API check exact-match only, against the "current and previous major" policy to be published -- verify the loader and fix it with a failing test first.
QUESTION: Should D include deleting the old core code one release later, or is that a separate plan?
