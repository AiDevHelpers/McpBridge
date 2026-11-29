# Migrate TokenSaver skills and intercepts to AiDevHelpers, with on/off toggles

Single implementation plan (merges the old plan and resume note). Branch from `wip`. Cross-repo: TokenSaver (`F:\aidevhelpers\TokenSaver`, branch `add-root-version-json`, clean except untracked `.vs/`) is the source; this repo is the target. Per repo rules, branch each repo with the same name and push the target branch first. No PR to `wip` unless the user asks.

## Status (2026-11-29)

| Unit | Status |
|---|---|
| 0 Classify (GATE) | Not started. Next step. |
| 1 AiDevHelpers settings store | Not started |
| 2 Move skills | Not started |
| 3 Intercepts in AiDevHelpers | Not started |
| 4 Clean up TokenSaver | Not started |

Nothing is implemented. Plan reviewed twice by read-only Sonnet agents; findings are marked (R#). Plan branch: `plan/tokensaver-migration-review-edits` (checkout `F:\aidevhelpers\wip`), pushed.

## Decisions (user, 2026-11-29)

- "Skills" = the instruction store plus a per-tool decision on TokenSaver MCP tools.
- Intercepts in scope: `ContextInterceptMiddleware`, `SimpleModelServerInterceptorService`, `DebuggerContextInterceptor`.
- The intercepts must run in AiDevHelpers: rebuilt as a call-tool filter on its own tools, after the TokenSaver tools move here. TokenSaver's copies are deleted.
- Toggles live in the AiDevHelpers MCP config and are read in-process by AiDevHelpers. TokenSaver does not read them, so there is no shared reader package.
- Hard move: delete from TokenSaver once it works here. No shims, no fallbacks.
- Tool use: TokenSaver `edit_file` for code edits; AiDevHelpers `git_plan` then `git_confirm` for git writes. `manage_plan create` returned 0 steps for this task; do not rely on it. Dogfood gap row "code migration" is in `~/.claude/docs/dogfood.md` and `tool-backlog.md`.
- Continue unit by unit without asking whether to continue; finish, check and commit each before the next.

## Ground facts

- (R1) `src/Helpers/ConfigHelper` here is a path resolver and redacted reader for external files (`ConfigFileKind`: RemoteDebugger, LaunchSettings, AppSettings, UserSettings, SolutionSettings). `ConfigTools` has only `config_resolve` and `config_read` and is `[SafeTool]`. There is no AiDevHelpers settings store, merge, watcher or writer. It has to be built. `ServerControl.Read()` (`McpServiceCollectionExtensions.cs:92`) is a precedent for an in-process read.
- (R2) TokenSaver's only link to AiDevHelpers is the NuGet package `AiDevHelpers.AgentHelpers` (`TokenSaver.MCP.csproj:29`). AiDevHelpers must never reference TokenSaver packages.
- (R7) The intercepts are per-server HTTP middleware (`Program.cs` lines 109 to 114: EndpointAuth, DebuggerContext via `app.UseDebuggerContextInterceptor()`, FaultTracking, WorkspaceScope, AgentDetection, ContextIntercept). A filter in the AiDevHelpers server cannot see calls made to TokenSaver's tools: `AddCallToolFilter` (`McpServiceCollectionExtensions.cs:88`) wraps only its own tools and `src/` has no proxy code. So the intercepts can act on TokenSaver tools only after those tools move here.
- (R6) `ContextInterceptMiddleware` relies on `WorkspaceScope` and `AgentDetection`, which are TokenSaver middleware.

## Inventory (TokenSaver)

| Item | What it does | Current toggle |
|---|---|---|
| `ContextInterceptMiddleware` (330 lines) | For allowlisted tools (`build_adaptive_context` only, lines 43-48) cleans the `prompt` arg; optional draft-model guidance prefix; instruction injection | `ContextHelperConfig.AutoIntercept` (default on), `CodeHelperConfig.AutoEnabled` (default off), `CalibrationService.ResolveAutoEnabled` (own state) |
| `SimpleModelServerInterceptorService` (504 lines, `TokenSaver.Core/TokenSaver.CodeHelper/AutoWorkflow/`) | Draft-model classification used by the middleware | `CodeHelperConfig.AutoEnabled`, Calibration toggle |
| `DebuggerContextInterceptor` (111 lines) | Times every HTTP request, reads `X-Extension-Type`, records telemetry through `IDebuggerEventCapture` | none |

(R4) Middleware dependencies: `ContextCleanerService` (`TokenSaver.Common/TokenSaver.ContextHelper/Pipeline`, also used by `ContextPipelineService` in CodeHelper/Indexing, which stays), `InstructionOptimizerService` (instruction-store group), `CalibrationService`, `SimpleModelServerInterceptorService`.

(R5) `IDebuggerEventCapture` (`Common.Core/Contracts/DebuggerDiagnosticsContracts.cs`) is also used by `DebuggerEventService`, `DebuggerEventLogWriter`, `DebuggerEventStreamManager`, `DebuggerStreamingEndpoints`, `DebuggerAnalysisTools`. The interceptor is only one producer.

Config keys to retire (R4): the key definitions `TokenSaver.Config/TokenSaverBehaviorConfig.cs`, `ContextHelperConfig.cs`, `CodeHelperConfig.cs`, `CalibrationService.cs`; and `BehaviorConfigOverlay.cs`, `ConfigSchemaTemplates.cs`, `ManageConfigTools.cs`, `McpRegistrationCheckService.cs`, `AutoWorkflowTools.cs`, `CalibrationWeights.cs`, VS extension `McpSettingsFile.cs` and `SettingsViewModel.cs`, `VsCodeExt/src/mcpServerProcess.ts` (not yet verified to hold the keys). Tests: `BehaviorConfigOverlayTests`, `ConfigUpgradeServiceTests`, `WorkspaceConfigDefaultsTests`, `McpRegistrationCheckServiceTests`, `ManageConfigToolsTests`, `ContextInterceptMiddlewareTests`, `ContextInterceptRoutingTests`.

Skills: instruction store (`InstructionStoreService`, `InstructionCacheService`, `InstructionOptimizerService`, `InstructionAutoSplitter`, `InstructionManifest`, `InstructionSubDocParser`, `InstructionSyncResolver`, `GlobalInstructionCheck`, `FolderFileTable`, `InstructionTools`), the six `MCP.Tests/Instructions/*` files, `InstructionToolsTests`, and `TokenSaver.Docs/docs/instruction-store-contract.md`.

TokenSaver tool classes to classify: AccuracyTest, AdaptiveContextLoader, AutoWorkflow, CodeHelper, ContextDiagnostics, DebuggerAnalysis, DevLoop, Help, IndexChange, LanguageHelper, LocalModelHelper, ManageConfig, ManagedProcess, SemanticIndex, Session, TokenEconomy, WslControl.

Target already has: `ConfigTools`, `FileEditTools`, `LintTools`, `ModelServerTools`, `ManagedProcessRegistry`, `ErrorTools`, `TerminalSessionTools`, `IdeTools`, `DebuggerControlService`. Overlaps are merge candidates (check `ModelServerTools` against `SimpleModelServerInterceptorService`).

Paths: TokenSaver's contract docs are in `TokenSaver.Host/docs/` (for example `config-behavior-contract.md`); AiDevHelpers docs are in `docs/Host-MCP/`.

## Units

Do each unit to done, check it, and commit before the next. A unit marked GATE stops for the user's answer.

### 0. Classify (read-only; writes results into this file) — GATE
- One read-only Haiku pass keyed on "does the tool move?", given the repo path and told to edit nothing. Default: move; stay only with a stated reason. Classify every TokenSaver tool class and instruction-store type: **move**, **merge**, **stay**, **drop**.
- Output table columns: class, tools, decision, target, toggle key.
- (R3, R4) Settle the home of `ContextCleanerService`, `CalibrationService`, `InstructionOptimizerService`, and the fate of `build_adaptive_context` (the only intercept target).
- (R5) Settle the debugger telemetry flow: which `IDebuggerEventCapture` producers and consumers move.
- Intercepts and feasibility are already decided; not part of this gate.
- Write the table into this file, commit, push, then one sign-off from the user (AskUserQuestion) before unit 1.

### 1. AiDevHelpers settings store (new; R1)
- Design and build the store: file location (`%ProgramData%\AiDevHelpers\config.json` global, `.aidevhelpers/config.json` local), JSON schema, per-property merge with local over global, `FileSystemWatcher` live reload, redaction, tests. Read in-process.
- Writer: `config_set` as a new tool with its own safety class (not `[SafeTool]`), or a tray-only writer. Decide here.
- Toggle keys: `intercepts.contextClean`, `intercepts.draftGuidance`, `intercepts.debuggerTelemetry`, `skills.instructionStore`, one `skills.*` per moved group. Defaults: contextClean on, draftGuidance off, debuggerTelemetry on, skills on. A missing file means the defaults.
- Calibration is per-workspace today; the global plus local file replaces it explicitly. State how in the contract doc.
- Contract doc in `docs/Host-MCP/`. Surface through `config_read` and `config_resolve`.
- Acceptance test: flip a flag while the server runs and see the behavior change without restart.

### 2. Move skills (per unit 0 table)
- 2a: the instruction store group moves as a whole, including `InstructionOptimizerService` (the intercept's dependency, so this lands before unit 3). Tools keep their names, or the rename goes in the changelog.
- 2b onward: one sub-unit per other tool class (move, merge or drop), each ending in a commit. Tests move with them; `HelpTools` and `mcp-tools.md` updated.
- Each moved group gets its `skills.*` toggle; when off, the tools are not registered.
- Two MCP servers may briefly expose the same tool name; delete in TokenSaver in the same release as the move.

### 3. Intercepts in AiDevHelpers
- Rebuild as a call-tool filter (`AddCallToolFilter`, `McpServiceCollectionExtensions.cs:88`) on AiDevHelpers' own tools, including the moved TokenSaver tools. Register after the existing gate filter, and per tool group, not for all tools. Each filter short-circuits on its `intercepts.*` flag.
- **ContextIntercept**: read the tool name and `arguments["prompt"]` from `context.Params.Arguments` and mutate it. The raw body, the 25 MB bound and the `Request.Body` swap (`ContextInterceptMiddleware.cs:134,204`) no longer apply; drop them.
- **Scope and agent detection (named sub-task, R6)**: the middleware takes the workspace root from `IOptions<TokenSaverConfig>` (`:192`) and relies on `WorkspaceScope` and `AgentDetection` middleware. The filter derives scope from the existing toolset/repo lock (`McpServiceCollectionExtensions.cs:117`) and agent identity from the `AddAgentHelpers` adapters (line 75).
- **SimpleModelServerInterceptor**: moves with the middleware; merge with `ModelServerTools` where it overlaps.
- **Debugger telemetry (R5)**: not equivalent. The interceptor runs on every HTTP request and records `http-request` metrics and exceptions (`DebuggerContextInterceptor.cs:31,60,81`); a call-tool filter fires only on `tools/call`, so initialize, list-tools and SSE traffic drop out. Decision: per-tool-call timing, exceptions caught around `next(...)`; the contract doc records that the metric changes meaning. Move the capture pipeline (`DebuggerEventService`, writers, stream manager, endpoints, `DebuggerAnalysisTools` and tests) together, never the interceptor alone.
- On and off tests per intercept.

### 4. Clean up TokenSaver
- Delete the old intercepts, keys and tests (list under "Config keys to retire"), including the VS extension and `mcpServerProcess.ts`. Update `TokenSaver.Host/docs/config-behavior-contract.md` and `ManageConfig` in the same change (public contract).
- Remove dead code, schema entries, docs, `McpRegistrationCheckService` references; update `CLAUDE.md`, `AGENTS.md`, global agent instructions, and `~/.claude` hooks and rules that name moved tools.
- Cut-over order: AiDevHelpers branch pushed first, then TokenSaver. Changelog entry in both repos.

Verification: full gate here, build and tests in TokenSaver, then each toggle on and off from a real client (Claude Code over HTTP). Record every AiDevHelpers tool used in the dogfood log; log gaps.

## Risks
- Users of `AutoIntercept` and `AutoEnabled` lose those settings on the hard move; note it in both changelogs.
- Unit order: move skills (2) before intercepts (3); the filter cannot act on tools still in TokenSaver.
- The debugger metric changes meaning (per call, not per HTTP request).

## Open items
- Unit 0 gate: classification table and telemetry flow.
- `config_set` safety class (unit 1).
