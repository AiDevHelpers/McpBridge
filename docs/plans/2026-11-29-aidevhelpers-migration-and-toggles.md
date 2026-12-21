# Migrate AiDevHelpers skills and intercepts to AiDevHelpers, with on/off toggles

Single implementation plan (merges the old plan and resume note). Branch from `wip`. Cross-repo: AiDevHelpers (`F:\aidevhelpers\AiDevHelpers`, branch `add-root-version-json`, clean except untracked `.vs/`) is the source; this repo is the target. Per repo rules, branch each repo with the same name and push the target branch first. No PR to `wip` unless the user asks.

## Status (2026-12-05)

| Unit | Status |
|---|---|
| 0 Classify (GATE) | Done. Signed off by user 2026-11-29 (table in commit b426704). Instruction store move (2a) kept despite the stay classification. |
| 1 AiDevHelpers settings store | Done. Store, resolver, writer and tray tab are in wip (`src/Helpers/ConfigHelper/src/Settings/`, `docs/Host-MCP/settings-store-contract.md`). Acceptance tests pass: ConfigHelper 31/31, tray settings 10/10. |
| 2 Move skills | 2a done. 2b done except 2b-B, which is deferred to unit 3 (user choice 2026-12-05). `build_adaptive_context` is ported without the segment index. See the 2b status below. Decided 2026-12-01: ManageConfig is read-only over MCP; toggle changes apply on restart with a tray notice, so hot registration is not needed. |

2b status (checked against wip e8deaf3, 2026-12-05):
- Done: `ollama.endpoints` setting (2b-1), Ollama registry, health monitor and `list_ollama_endpoints`; process list/kill; DevLoop tools (run_tests, lint_fix, container_*, diff_summarize, build_watch); WSL tools; `code_work_*`; `edit_file`; `check_code`/`fix_code`; `clean_and_chat`; `model_route`.
- Not ported: the six `get_*` debugger-analysis tools and `clear_all_diagnostics` (into `ErrorTools`); `calibration`: dropped in 2b-C (2026-12-05). Its only consumer is AiDevHelpers's auto-workflow weights; AiDevHelpers `code_work` does not read them, and no store key exists. The weights and outcome log stay in AiDevHelpers until unit 4, which removes them; the stats it reported are lost on the move (decision taken without asking, per the user's instruction to proceed). `manage_config` get is covered by `config_read` with `settings: true` and `config_resolve` with kind `Settings` (both tested in `ConfigToolsTests`); its writes stay in the tray. `manage_plan`: dropped in 2b-D (2026-12-05). Its `create` builds a plan from a prompt with AiDevHelpers's planner, which AiDevHelpers does not have; `code_work_start` takes a plan the caller writes. `execute` maps to `code_work_execute`; `status` has no equivalent and is lost. Decision taken without asking, per the user's instruction.
- `analyze_context_segmentation` and `record_context_session`: dropped in 2b-E (2026-12-05). They read AiDevHelpers's segment index, which AiDevHelpers does not port; `build_adaptive_context` already runs without it. Decision taken without asking.
- Toggles (2b-F, 2026-12-05): `skills.adaptiveContext`, `skills.processTools` and `skills.wslTools` gate their tools at startup (default on). `skills.instructionStore` already gated. Startup reads the global file only, so a repo file can't turn these off at registration; the settings view still shows repo values. Not done: the tray's "restart pending" notice.
- Docs: `src/Common/src/Resources/mcp-tools.md` lacks rows for most ported tools listed above; `DocsMatchCodeTests` checks `docs/ide-bridge.md` and `conformance/protocol.md`, not `mcp-tools.md`.
- Open: 2b-B (six `get_*` debugger tools and `clear_all_diagnostics`), deferred to unit 3 because they read the capture pipeline. Tray "restart pending" notice for toggles. `mcp-tools.md` rows for ported tools. Setup: `git submodule update --init --recursive` (IdeHelpers has a nested ProcessHelpers submodule).
| 3 Intercepts in AiDevHelpers | Done: 3a capture stores and tools, 3b context-clean filter, 3c debugger telemetry, 3d draft-model interceptor (on `wip`). |
| 4 Clean up AiDevHelpers | In progress, blocked. Intercept removal is uncommitted in `F:\aidevhelpers\AiDevHelpers-wt\unit4-cleanup` and does not build until the old AiDevHelpers packages are replaced. Continues under `docs/plans/2026-12-05-aidevhelpers-port-stay-tools.md`. |

Implemented: unit 1, the unit 2a instruction store, unit 2b except 2b-B (see 2b status above), and unit 3. Unit 4 is in progress. Plan reviewed twice by read-only Sonnet agents; findings are marked (R#). Plan branch: `plan/aidevhelpers-migration-review-edits` (checkout `F:\aidevhelpers\wip`), pushed.

## Decisions (user, 2026-11-29)

- "Skills" = the instruction store plus a per-tool decision on AiDevHelpers MCP tools.
- Intercepts in scope: `ContextInterceptMiddleware`, `SimpleModelServerInterceptorService`, `DebuggerContextInterceptor`.
- The intercepts must run in AiDevHelpers: rebuilt as a call-tool filter on its own tools, after the AiDevHelpers tools move here. AiDevHelpers's copies are deleted.
- Toggles live in the AiDevHelpers MCP config and are read in-process by AiDevHelpers. AiDevHelpers does not read them, so there is no shared reader package.
- Hard move: delete from AiDevHelpers once it works here. No shims, no fallbacks.
- Repo-level off switch (user, 2026-11-29): intercepts are on by default for every project, and a repo can turn any of them off in its own `.aidevhelpers/config.json` if issues arise. The repo file overrides the global value per key.
- Tool use: AiDevHelpers `edit_file` for code edits; AiDevHelpers `git_plan` then `git_confirm` for git writes. `manage_plan create` returned 0 steps for this task; do not rely on it. Dogfood gap row "code migration" is in `~/.claude/docs/dogfood.md` and `tool-backlog.md`.
- Continue unit by unit without asking whether to continue; finish, check and commit each before the next.
- Ollama endpoints (user, 2026-12-01): `list_ollama_endpoints` is ported (not dropped). The endpoint list lives in the settings store, which needs a list-valued key first (today it holds only booleans). Sub-unit 2b-1 starts with that store extension, then the `OllamaEndpointRegistry` port (AiDevHelpers `AiDevHelpers.OllamaIntegration`, 373 lines) and its health monitor. The store extension needs its own answer on how a repo list merges with the global list (default proposed: a repo list replaces the global list).
- ManageConfig (user, 2026-12-01): read-only in AiDevHelpers. Reads move to `ConfigTools`; the write actions are not exposed over MCP (tray writes only).
- Toggle changes (user, 2026-12-01): a `skills.*` or `intercepts.*` change takes effect on restart. The server reports that a restart is pending, and the tray shows a notice and offers a restart. The pending state is observable so the tray can detect it and trigger the restart.

## Ground facts

- (R1) `src/Helpers/ConfigHelper` here is a path resolver and redacted reader for external files (`ConfigFileKind`: RemoteDebugger, LaunchSettings, AppSettings, UserSettings, SolutionSettings). `ConfigTools` has only `config_resolve` and `config_read` and is `[SafeTool]`. There is no AiDevHelpers settings store, merge, watcher or writer. It has to be built. `ServerControl.Read()` (`McpServiceCollectionExtensions.cs:92`) is a precedent for an in-process read.
- (R2) AiDevHelpers's only link to AiDevHelpers is the NuGet package `AiDevHelpers.AgentHelpers` (`AiDevHelpers.MCP.csproj:29`). AiDevHelpers must never reference AiDevHelpers packages.
- (R7) The intercepts are per-server HTTP middleware (`Program.cs` lines 109 to 114: EndpointAuth, DebuggerContext via `app.UseDebuggerContextInterceptor()`, FaultTracking, WorkspaceScope, AgentDetection, ContextIntercept). A filter in the AiDevHelpers server cannot see calls made to AiDevHelpers's tools: `AddCallToolFilter` (`McpServiceCollectionExtensions.cs:86`) wraps only its own tools and `src/` has no proxy code. So the intercepts can act on AiDevHelpers tools only after those tools move here.
- (R6) `ContextInterceptMiddleware` relies on `WorkspaceScope` and `AgentDetection`, which are AiDevHelpers middleware.

## Inventory (AiDevHelpers)

| Item | What it does | Current toggle |
|---|---|---|
| `ContextInterceptMiddleware` (330 lines) | For allowlisted tools (`build_adaptive_context` only, lines 43-48) cleans the `prompt` arg; optional draft-model guidance prefix; instruction injection | `ContextHelperConfig.AutoIntercept` (default on), `CodeHelperConfig.AutoEnabled` (default off), `CalibrationService.ResolveAutoEnabled` (own state) |
| `SimpleModelServerInterceptorService` (504 lines, `AiDevHelpers.Core/AiDevHelpers.CodeHelper/AutoWorkflow/`) | Draft-model classification used by the middleware | `CodeHelperConfig.AutoEnabled`, Calibration toggle |
| `DebuggerContextInterceptor` (111 lines) | Times every HTTP request, reads `X-Extension-Type`, records telemetry through `IDebuggerEventCapture` | none |

(R4) Middleware dependencies: `ContextCleanerService` (`AiDevHelpers.Common/AiDevHelpers.ContextHelper/Pipeline`, also used by `ContextPipelineService` in CodeHelper/Indexing, which stays), `InstructionOptimizerService` (instruction-store group), `CalibrationService`, `SimpleModelServerInterceptorService`.

(R5) `IDebuggerEventCapture` (`Common.Core/Contracts/DebuggerDiagnosticsContracts.cs`) is also used by `DebuggerEventService`, `DebuggerEventLogWriter`, `DebuggerEventStreamManager`, `DebuggerStreamingEndpoints`, `DebuggerAnalysisTools`. The interceptor is only one producer.

Config keys to retire (R4): the key definitions `AiDevHelpers.Config/AiDevHelpersBehaviorConfig.cs`, `ContextHelperConfig.cs`, `CodeHelperConfig.cs`, `CalibrationService.cs`; and `BehaviorConfigOverlay.cs`, `ConfigSchemaTemplates.cs`, `ManageConfigTools.cs`, `McpRegistrationCheckService.cs`, `AutoWorkflowTools.cs`, `CalibrationWeights.cs`, VS extension `McpSettingsFile.cs` and `SettingsViewModel.cs`, `VsCodeExt/src/mcpServerProcess.ts` (not yet verified to hold the keys). Tests: `BehaviorConfigOverlayTests`, `ConfigUpgradeServiceTests`, `WorkspaceConfigDefaultsTests`, `McpRegistrationCheckServiceTests`, `ManageConfigToolsTests`, `ContextInterceptMiddlewareTests`, `ContextInterceptRoutingTests`.

Skills: instruction store (`InstructionStoreService`, `InstructionCacheService`, `InstructionOptimizerService`, `InstructionAutoSplitter`, `InstructionManifest`, `InstructionSubDocParser`, `InstructionSyncResolver`, `GlobalInstructionCheck`, `FolderFileTable`, `InstructionTools`), the six `MCP.Tests/Instructions/*` files, `InstructionToolsTests`, and `AiDevHelpers.Docs/docs/instruction-store-contract.md`.

AiDevHelpers tool classes to classify: AccuracyTest, AdaptiveContextLoader, AutoWorkflow, CodeHelper, ContextDiagnostics, DebuggerAnalysis, DevLoop, Help, IndexChange, LanguageHelper, LocalModelHelper, ManageConfig, ManagedProcess, SemanticIndex, Session, TokenEconomy, WslControl.

Target already has: `ConfigTools`, `FileEditTools`, `LintTools`, `ModelServerTools`, `ManagedProcessRegistry`, `ErrorTools`, `TerminalSessionTools`, `IdeTools`, `DebuggerControlService`. Overlaps are merge candidates (check `ModelServerTools` against `SimpleModelServerInterceptorService`).

Paths: AiDevHelpers's contract docs are in `AiDevHelpers.Host/docs/` (for example `config-behavior-contract.md`); AiDevHelpers docs are in `docs/Host-MCP/`.

## Units

Do each unit to done, check it, and commit before the next. A unit marked GATE stops for the user's answer.

### 0. Classify (read-only; writes results into this file) — GATE
- One read-only Haiku pass keyed on "does the tool move?", given the repo path and told to edit nothing. Default: move; stay only with a stated reason. Classify every AiDevHelpers tool class and instruction-store type: **move**, **merge**, **stay**, **drop**.
- Output table columns: class, tools, decision, target, toggle key.
- (R3, R4) Settle the home of `ContextCleanerService`, `CalibrationService`, `InstructionOptimizerService`, and the fate of `build_adaptive_context` (the only intercept target).
- (R5) Settle the debugger telemetry flow: which `IDebuggerEventCapture` producers and consumers move.
- Intercepts and feasibility are already decided; not part of this gate.
- Result (Haiku pass, 2026-11-29; decisions by name and role, method bodies not compared; signed off by user 2026-11-29):

| class (file in AiDevHelpers.MCP/Tools) | tools | decision | target | reason |
|---|---|---|---|---|
| AccuracyTest | agent_config | stay | - | Per-agent prompt and temperature tuning; no AiDevHelpers equivalent. |
| AdaptiveContextLoader | analyze_context_segmentation, build_adaptive_context, record_context_session | move (decided 2026-11-29) | AiDevHelpers (unit 2) | Tied to AiDevHelpers's context pipeline, but `build_adaptive_context` is the only target of contextClean, which now runs in AiDevHelpers. |
| AutoWorkflow | code_work, calibration | merge | CodeWorkTools (code_work_*); calibration to ConfigTools | `code_work` duplicates `code_work_start/continue/confirm/execute`. |
| CodeHelper | code_index, edit_file, manage_plan | merge | edit_file to FileEditTools; manage_plan to CodeWorkTools; code_index stays | `edit_file` duplicates `file_edit`. `code_index` is AiDevHelpers-only. |
| ContextDiagnostics | context_diag | stay | - | Diagnoses AiDevHelpers's context pipeline. |
| DebuggerAnalysis | get_captured_problems, get_problems_by_file, get_problems_by_severity, get_problem_summary, get_debug_events, get_high_priority_issues, clear_all_diagnostics | merge | ErrorTools | Same captured-problem store as `error_list` and `error_snapshot`. |
| DevLoop | container_logs, container_start, container_stop, container_restart, container_exec, diff_summarize, run_tests, lint_fix, build_watch | merge | ContainerTools, DiffSummarizeTools, TestingTools, LintTools | Most duplicate existing tools. `build_watch` is the only unique piece. |
| Help | help | stay | - | Renders AiDevHelpers's own tool registry. |
| IndexChange | index_files_changed | stay | - | Incremental update for the semantic index; moves with SemanticIndex if that moves. |
| LanguageHelper | check_code, fix_code | merge | LintTools (check_code); FixCodeTools (fix_code) | Same job as `lint_check` and `fix_code`. Name collision on `fix_code`: pick one owner. |
| LocalModelHelper | clean_and_chat, build_concise_context, set_agent_preference, context_hygiene, register_mcp_providers, list_ollama_endpoints | merge (partial) | ModelServerTools for `clean_and_chat`, `list_ollama_endpoints`; rest stay | Context tools are AiDevHelpers-specific. |
| ManageConfig | manage_config | merge | ConfigTools | Overlaps `config_read`/`config_resolve`; write paths need porting. |
| ManagedProcess | process_list, process_kill | merge | ManagedProcessRegistry (expose as tools) | Registry exists here; no tools exposed. |
| SemanticIndex | index_repo, index_pause, index_status, semantic_grep | stay | - | Ollama-backed; AiDevHelpers has no semantic search. |
| Session | session_snapshot, session_restore | stay | - | Context blobs under `.aidevhelpers\sessions`. |
| TokenEconomy | token_budget, model_route, token_savings_report, worth_keeping | merge (partial) | ModelServerTools for `model_route` | `model_route` duplicates AiDevHelpers' tool; budget and savings reporting stays. |
| WslControl | wsl_status, wsl_health, wsl_do, wsl_run, wsl_debug_setup | merge | WslTools | AiDevHelpers `wsl` covers most; port `wsl_debug_setup` as the unique piece. |

Instruction-store group (AiDevHelpers `Services\`): **stay** as a whole. It is a AiDevHelpers-only pipeline (`InstructionStoreService`, `InstructionCacheService`, `InstructionOptimizerService`, `InstructionAutoSplitter`, `InstructionManifest`, `InstructionSubDocParser`, `InstructionSyncResolver`, `GlobalInstructionCheck`, `FolderFileTable`, and tool file `InstructionTools` with `list_instructions`, `get_instruction`). Unverified: any overlap with AiDevHelpers `repo_setup`. **Decided (user, 2026-11-29):** the group moves (unit 2a) despite the stay classification.

Not found in Tools\ (listed only as deferred tools): `set_breakpoint`, `list_breakpoints`, `remove_breakpoint`, `start_debugger`, `stop_debugger`, `start_debug_session`, `stop_debug_session`, `get_debug_state`, `get_debug_output`, `search_debug_output`, `clear_debug_output`, `launch_ide`, `stop_ide`, `query_ide_status`, `get_last_test_result`, `execute_step`. User decision (2026-11-29): find an AiDevHelpers tool that matches each one's purpose, and make the intercept skills use the preferred tool path (VS bridge `ide_*` or standalone), per the preference setting. Map each tool to its AiDevHelpers match before unit 2 starts.

| AiDevHelpers tool | AiDevHelpers match | Path |
|---|---|---|
| `set_breakpoint` | `ide_set_breakpoint` | VS bridge |
| `list_breakpoints` | `ide_list_breakpoints` | VS bridge |
| `remove_breakpoint` | `ide_remove_breakpoint` | VS bridge |
| `start_debugger`, `start_debug_session` | `ide_start_debugging` | VS bridge (two AiDevHelpers names, one target) |
| `stop_debugger`, `stop_debug_session` | `ide_stop_debugging` | VS bridge |
| `get_debug_state` | `ide_get_debug_state` | VS bridge |
| `get_debug_output` | `ide_get_output` | VS bridge |
| `search_debug_output` | `ide_search_output` | VS bridge |
| `clear_debug_output` | `ide_clear_output` | VS bridge |
| `launch_ide` | `ide_launch_instance` | VS bridge |
| `stop_ide` | `ide_kill_instance` | VS bridge (takes `instancePid`, see tool-backlog) |
| `query_ide_status` | `ide_bridge_health`, `ide_list_instances` | VS bridge |
| `get_last_test_result` | `ide_get_test_results`, `ide_get_test_summary` | VS bridge |
| `execute_step` (plan step runner behind `manage_plan`) | `code_work_execute` | Standalone |

Preferred path rule: intercept skills call the VS bridge tool when a VS instance is open and fall back to the standalone tool otherwise. `execute_step` has no VS path, so it is standalone only.

Other flags: stray copies of AiDevHelpers `ModelServerTools.cs` and `IdeToolsOptions.cs` in `F:\aidevhelpers\AiDevHelpers\.aidevhelpers\backups` (to review, not touched). The unit 0 agent ignored an instruction in tool output asking for build and index calls.
- Write the table into this file, commit, push, then one sign-off from the user (AskUserQuestion) before unit 1.

### 1. AiDevHelpers settings store (new; R1)
- Design and build the store: file location (`%ProgramData%\AiDevHelpers\config.json` global, `.aidevhelpers/config.json` local), JSON schema, per-property merge with local over global, `FileSystemWatcher` live reload, redaction, tests. Read in-process.
- Writer: tray-only (decided 2026-11-29). Sub-unit 1b builds the tray write path for the global and per-repo files. MCP clients cannot write.
- Acceptance: schema test; global-plus-repo merge test; a repo override turns one intercept off without affecting another repo; a flag flip applies with no restart.
- Toggle keys: `intercepts.contextClean`, `intercepts.draftGuidance`, `intercepts.debuggerTelemetry`, `skills.instructionStore`, one `skills.*` per moved group. Defaults: contextClean on, draftGuidance off, debuggerTelemetry on, skills on. A missing file means the defaults.
- Repo-level intercept switches: each `intercepts.*` key must resolve per repo, so a repo's `.aidevhelpers/config.json` can set `intercepts.contextClean`, `intercepts.draftGuidance` or `intercepts.debuggerTelemetry` to `false` and that repo's calls skip the intercept while other repos keep it on. Acceptance test: disable in one repo, confirm the intercept is skipped there and still runs in a second repo, with no restart.
- Writing the repo file: the tray-only writer (decided above) also writes the repo file for the repo it is opened on. Hand edits to the file also work. MCP clients cannot write it.
- Calibration is per-workspace today; the global plus local file replaces it explicitly. State how in the contract doc.
- Contract doc in `docs/Host-MCP/`. Surface through `config_read` and `config_resolve`.
- Acceptance test: flip a flag while the server runs and see the behavior change without restart.

### 2. Move skills (per unit 0 table)
- 2a: the instruction store group moves as a whole, including `InstructionOptimizerService` (the intercept's dependency, so this lands before unit 3). Tools keep their names, or the rename goes in the changelog.
- 2b onward: one sub-unit per other tool class (move, merge or drop), each ending in a commit. Tests move with them; `HelpTools` and `mcp-tools.md` updated.
- Move `build_adaptive_context` here (decided 2026-11-29; contextClean needs it).
- Each moved group gets its `skills.*` toggle; when off, the tools are not registered. Registration reads the toggle at startup, so a change needs a restart unless hot registration is built; decide in unit 2.
- Acceptance: each moved tool is callable here and absent from AiDevHelpers; a `skills.*` flag off hides its tools.
- Two MCP servers may briefly expose the same tool name; delete in AiDevHelpers in the same release as the move.

### Gate before unit 3: `ide_kill_instance` takes `instancePid` (user decision 2026-11-29)
- Needed so `stop_ide` can target one of two instances on the same solution (tool-backlog row).

### 3. Intercepts in AiDevHelpers
- Rebuild as a call-tool filter (`AddCallToolFilter`, `McpServiceCollectionExtensions.cs:86`) on AiDevHelpers' own tools, including the moved AiDevHelpers tools. Register after the existing gate filter, and per tool group, not for all tools. Each filter short-circuits on its `intercepts.*` flag.
- **ContextIntercept**: read the tool name and `arguments["prompt"]` from `context.Params.Arguments` and mutate it. The raw body, the 25 MB bound and the `Request.Body` swap (`ContextInterceptMiddleware.cs:134,204`) no longer apply; drop them.
- **Scope and agent detection (named sub-task, R6)**: the middleware takes the workspace root from `IOptions<AiDevHelpersConfig>` (`:193-194`) and relies on `WorkspaceScope` and `AgentDetection` middleware. The filter derives scope from the existing toolset/repo lock (`McpServiceCollectionExtensions.cs:117`) and agent identity from the `AddAgentHelpers` adapters (line 75).
- **SimpleModelServerInterceptor**: moves with the middleware; merge with `ModelServerTools` where it overlaps.
- **Debugger telemetry (R5)**: not equivalent. The interceptor runs on every HTTP request and records `http-request` metrics and exceptions (`DebuggerContextInterceptor.cs:31,57,66`); a call-tool filter fires only on `tools/call`, so initialize, list-tools and SSE traffic drop out. Decision: per-tool-call timing, exceptions caught around `next(...)`; the contract doc records that the metric changes meaning. Move the capture pipeline (`DebuggerEventService`, writers, stream manager, endpoints, `DebuggerAnalysisTools` and tests) together, never the interceptor alone.
- On and off tests per intercept.

### 4. Clean up AiDevHelpers
- Delete the old intercepts, keys and tests (list under "Config keys to retire"), including the VS extension and `mcpServerProcess.ts`. Update `AiDevHelpers.Host/docs/config-behavior-contract.md` and `ManageConfig` in the same change (public contract).
- Remove dead code, schema entries, docs, `McpRegistrationCheckService` references; update `CLAUDE.md`, `AGENTS.md`, global agent instructions, and `~/.claude` hooks and rules that name moved tools.
- Cut-over order: AiDevHelpers branch pushed first, then AiDevHelpers. Changelog entry in both repos.

Verification: full gate here, build and tests in AiDevHelpers, then each toggle on and off from a real client (Claude Code over HTTP). Record every AiDevHelpers tool used in the dogfood log; log gaps.

## Risks
- Users of `AutoIntercept` and `AutoEnabled` lose those settings on the hard move; note it in both changelogs.
- Unit order: move skills (2) before intercepts (3); the filter cannot act on tools still in AiDevHelpers.
- The debugger metric changes meaning (per call, not per HTTP request).

## Open items
- Resolved (user, 2026-11-29): telemetry flow is per-call timing in the moved capture pipeline; `ide_kill_instance` gets `instancePid` before unit 3 maps `stop_ide` to it.
- Resolved: toggle writer is tray-only (`config_set` not needed).
- Verified: `VsCodeExt/src/mcpServerProcess.ts` sets `AIDEVHELPERS_AiDevHelpers__CodeHelper__AutoEnabled` (line 175) and has no `AutoIntercept`. It is a retire target in unit 4.
