# Migrate TokenSaver skills and intercepts to AiDevHelpers, with on/off toggles

Branch from `wip`. Cross-repo: TokenSaver (`F:\aidevhelpers\TokenSaver`) is the source; this repo is the target. Per repo rules, branch each repo with the same name and push the target branch first.

Decisions (user, 2026-11-29):
- "Skills" = the instruction store plus a per-tool decision on TokenSaver MCP tools.
- Intercepts in scope: `ContextInterceptMiddleware`, `SimpleModelServerInterceptorService`, `DebuggerContextInterceptor`.
- Toggles live in the AiDevHelpers MCP config; TokenSaver reads them from there.
- Cutover is a hard move: delete from TokenSaver once it works here. No shims, no fallbacks.

Revised 2026-11-29 after a read-only Sonnet review. Findings that changed the plan are marked (R#).

## Ground facts

- (R1) `src/Helpers/ConfigHelper` here is a path resolver and redacted reader for external files (`ConfigFileKind`: RemoteDebugger, LaunchSettings, AppSettings, UserSettings, SolutionSettings). `ConfigTools` has only `config_resolve` and `config_read` and is `[SafeTool]`. There is no AiDevHelpers settings store, merge, watcher or writer. It has to be built.
- (R2) TokenSaver has no reference to AiDevHelpers config. Its only link is the NuGet package `AiDevHelpers.AgentHelpers` (`TokenSaver.MCP.csproj` ~line 29). AiDevHelpers must never reference TokenSaver packages (no cycle).
- (R7) The intercepts are per-server HTTP middleware (`Program.cs` lines 109 to 114: EndpointAuth, DebuggerContext via `app.UseDebuggerContextInterceptor()`, FaultTracking, WorkspaceScope, AgentDetection, ContextIntercept). A middleware in the AiDevHelpers server cannot see calls made to TokenSaver's tools. Confirmed by review (2026-11-29): `AddCallToolFilter` (`McpServiceCollectionExtensions.cs:88`) wraps only AiDevHelpers' own tools and `src/` has no proxy or forwarding code. Only a client-side hook (Claude Code `PreToolUse`) can affect TokenSaver calls.
- (R6) `ContextInterceptMiddleware` relies on `WorkspaceScope` and `AgentDetection`, which stay in TokenSaver.

## Inventory (TokenSaver)

| Item | What it does | Current toggle |
|---|---|---|
| `ContextInterceptMiddleware` (330 lines) | For allowlisted tools (`build_adaptive_context` only) cleans the `prompt` arg; optional draft-model guidance prefix; instruction injection | `ContextHelperConfig.AutoIntercept` (default on), `CodeHelperConfig.AutoEnabled` (default off), `CalibrationService.ResolveAutoEnabled` (own state) |
| `SimpleModelServerInterceptorService` (504 lines) | Draft-model classification used by the middleware | `CodeHelperConfig.AutoEnabled`, Calibration toggle |
| `DebuggerContextInterceptor` (111 lines) | Times every HTTP request, records telemetry through `IDebuggerEventCapture` | none |

(R4) Middleware dependencies: `ContextCleanerService` (`TokenSaver.Common/TokenSaver.ContextHelper/Pipeline`, also used by `ContextPipelineService` in CodeHelper/Indexing, which stays), `InstructionOptimizerService` (instruction-store group), `CalibrationService`, `SimpleModelServerInterceptorService`.

(R5) `IDebuggerEventCapture` (`Common.Core/Contracts/DebuggerDiagnosticsContracts.cs`) is also used by `DebuggerEventService`, `DebuggerEventLogWriter`, `DebuggerEventStreamManager`, `DebuggerStreamingEndpoints`, `DebuggerAnalysisTools`. The interceptor is only one producer.

Config keys to retire or re-home (R4), beyond unit 6's earlier list: the key definitions `TokenSaver.Config/TokenSaverBehaviorConfig.cs`, `ContextHelperConfig.cs`, `CodeHelperConfig.cs`, `CalibrationService.cs`; and `BehaviorConfigOverlay.cs`, `ConfigSchemaTemplates.cs`, `ManageConfigTools.cs`, `McpRegistrationCheckService.cs`, `AutoWorkflowTools.cs`, `CalibrationWeights.cs`, VS extension `McpSettingsFile.cs` and `SettingsViewModel.cs`, `VsCodeExt/src/mcpServerProcess.ts`. Tests: `BehaviorConfigOverlayTests`, `ConfigUpgradeServiceTests`, `WorkspaceConfigDefaultsTests`, `McpRegistrationCheckServiceTests`, `ManageConfigToolsTests`.

Skills: instruction store (`InstructionStoreService`, `InstructionCacheService`, `InstructionOptimizerService`, `InstructionAutoSplitter`, `InstructionManifest`, `InstructionSubDocParser`, `InstructionSyncResolver`, `GlobalInstructionCheck`, `FolderFileTable`, `InstructionTools`), the six `MCP.Tests/Instructions/*` files, `InstructionToolsTests`, and `TokenSaver.Docs/docs/instruction-store-contract.md`.

TokenSaver tool classes to classify: AccuracyTest, AdaptiveContextLoader, AutoWorkflow, CodeHelper, ContextDiagnostics, DebuggerAnalysis, DevLoop, Help, IndexChange, LanguageHelper, LocalModelHelper, ManageConfig, ManagedProcess, SemanticIndex, Session, TokenEconomy, WslControl.

Target already has: `ConfigTools`, `FileEditTools`, `LintTools`, `ModelServerTools`, `ManagedProcessRegistry`, `ErrorTools`, `TerminalSessionTools`, `IdeTools`, `DebuggerControlService`. Overlaps are merge candidates.

Paths: TokenSaver's contract docs are in `TokenSaver.Host/docs/` (for example `config-behavior-contract.md`); AiDevHelpers docs are in `docs/Host-MCP/`.

## Units

Do each unit to done, check it, and commit before the next. A unit marked GATE stops for the user's answer.

### 0. Classify and feasibility (read-only; writes results into this file) — GATE
- Classify every TokenSaver tool class and instruction-store type: **move**, **merge**, **stay**, **drop**. Haiku subagents, read-only, one per area.
- (R3, R4) Decide the home of `ContextCleanerService`, `CalibrationService`, `InstructionOptimizerService`, and the fate of `build_adaptive_context` (the only intercept target).
- (R5) Decide the debugger telemetry flow: who produces `IDebuggerEventCapture` events once the interceptor is gone.
- (R7) Feasibility is answered: no (see ground facts). No spike or subagent needed; just confirm the `AddCallToolFilter` scope. Pick one per intercept:
  1. **Keep in TokenSaver, toggle only**: the code stays; AiDevHelpers config owns the flag. Cheapest, and the only option for `ContextIntercept` if it stays with the cleaner and instruction injection. Likely outcome for `ContextIntercept`, `SimpleModelServerInterceptor` and `DebuggerContextInterceptor`.
  2. **Rebuild as AiDevHelpers-side behavior**: apply to AiDevHelpers' own tools (for example a pre-call prompt cleaner in its server), not to TokenSaver calls.
  3. **Drop** the intercept. Plausible, since `build_adaptive_context` is the only target.
  4. **Client hook installed by `repo_setup`** (Claude Code `PreToolUse`): the only way to touch TokenSaver calls from outside; sits outside both repos.
- Output template: table with columns class, tools, decision (move/merge/stay/drop), target, toggle key. Plus the per-intercept decision and a revised unit list. The user signs off before unit 1.

### 1. AiDevHelpers settings store (new; R1)
- Design and build the store: file location (`%ProgramData%\AiDevHelpers\config.json` global, `.aidevhelpers/config.json` local), JSON schema, per-property merge with local over global, `FileSystemWatcher` live reload, redaction, tests.
- Writer: `config_set` as a new tool with its own safety class (not `[SafeTool]`), or a tray-only writer. Decide here.
- Toggle keys: `intercepts.contextClean`, `intercepts.draftGuidance`, `intercepts.debuggerTelemetry`, `skills.instructionStore`, one `skills.*` per moved group. Defaults: contextClean on, draftGuidance off, debuggerTelemetry on, skills on.
- Contract doc in `docs/Host-MCP/`. Surface through `config_read` and `config_resolve`.
- Cross-process read rule: TokenSaver is HTTP and long-lived. Decide file watch versus read per request, and the default when the file is missing. Acceptance test: flip a flag while TokenSaver runs and see the intercept change without restart.
- Calibration is per-workspace today; the global plus local file replaces it explicitly. State how in the contract doc.

### 2. Shared reader contract (R2)
- A small reader consumed by both repos: either a NuGet package published from this repo (reader only, no MCP or ASP.NET dependencies) or a documented JSON schema each repo parses. Decide in unit 0; the package is preferred because it keeps one merge implementation.
- Dependency rule: this repo never references TokenSaver packages. Add a test or CI check that fails on that reference.
- Release checklist: publish the reader package and bump the `AiDevHelpers.AgentHelpers` version (TokenSaver gets the reader through it, currently 1.0.4-alpha at `TokenSaver.MCP.csproj:29`); changelog entry in both repos.
- Cut-over order across repos: publish the reader package, land TokenSaver reading the toggles (unit 3), then remove old keys and move code (units 4 to 6). Push the AiDevHelpers branch before TokenSaver's.

### 3. TokenSaver reads the toggles (merged with the old unit 2)
- Replace `ContextHelperConfig.AutoIntercept`, `CodeHelperConfig.AutoEnabled` and the Calibration auto-enable path with the AiDevHelpers flags for whichever intercepts unit 0 keeps in TokenSaver.
- Each intercept short-circuits to pass-through when its flag is off. On and off tests in `ContextInterceptMiddlewareTests` and `ContextInterceptRoutingTests`.
- Remove the replaced keys from every file listed under "Config keys to retire", including the VS extension and `mcpServerProcess.ts`, and update their tests. Update `TokenSaver.Host/docs/config-behavior-contract.md` and `ManageConfig` in the same change (public contract).

### 4. Intercepts in AiDevHelpers (user decision 2026-11-29: they must run here)
- Decision: option 2. Rebuild the three intercepts as a call-tool filter (`AddCallToolFilter`, `McpServiceCollectionExtensions.cs:88`) acting on AiDevHelpers' own tools, which includes the TokenSaver tools once they move (unit 5). Not option 1 or 4. TokenSaver's copies are deleted in unit 6.
- Ordering: this unit now lands after unit 5, because the filter only sees tools hosted in this server (`build_adaptive_context`, the only target, and `InstructionOptimizerService` must move first). Swap units 4 and 5 when renumbering.
- Port the cleaner, draft-model guidance and instruction injection; keep the 25 MB body bound if request bodies are inspected. Each filter short-circuits on its `intercepts.*` flag.
- Telemetry (R5): either keep `DebuggerContextInterceptor` in TokenSaver behind its toggle, or move the whole debugger capture pipeline (`DebuggerEventService`, writers, stream manager, endpoints, `DebuggerAnalysisTools` and tests) together. Never delete the interceptor alone.
- Cross-process boundary (R6) recorded in the contract doc: scope and agent detection are not visible across servers.

### 5. Move skills (per unit 0 table)
- Instruction store group moves as a whole, including `InstructionOptimizerService` (the middleware's dependency, so this unit lands before any intercept unit that depends on it, or the intercept stays in TokenSaver and keeps a reference). Tools keep their names or the rename goes in the changelog.
- Other tool classes: one sub-unit each (move, merge, drop), tests move with them, `HelpTools` and `mcp-tools.md` updated.
- Each moved group gets its `skills.*` toggle; when off, the tools are not registered.

### 6. Clean up TokenSaver
- Remove dead code, schema entries, docs, VS extension settings, `McpRegistrationCheckService` references; update `CLAUDE.md`, `AGENTS.md` and global agent instructions naming moved tools, including `~/.claude` hooks and rules that name TokenSaver tools. Check whether `VsCodeExt/src/mcpServerProcess.ts` holds the retired keys (not yet verified).

### 7. Verify
- Full gate here; build and tests in TokenSaver. Exercise each toggle on and off from a real client (Claude Code over HTTP).
- Record every AiDevHelpers tool used in the dogfood log; log gaps (see the "code migration" row).

## Risks
- Intercepts may not be portable across servers (R7); unit 0 settles this before any move.
- Two MCP servers may briefly expose the same tool name; delete in TokenSaver in the same release as the move.
- Users of `AutoIntercept` and `AutoEnabled` lose those settings on the hard move; note it in both changelogs.
- Unit order: move skills (5) before intercepts (4); the filter cannot act on tools that still live in TokenSaver.
- Scope and agent detection (`WorkspaceScope`, `AgentDetection`) stay in TokenSaver; the AiDevHelpers filter needs its own equivalents or must not depend on them (R6).

## Open items
- Unit 0 gate: classification table, intercept decisions, telemetry flow.
- Shared reader: NuGet package or documented JSON (unit 0).
- `config_set` safety class (unit 1).
