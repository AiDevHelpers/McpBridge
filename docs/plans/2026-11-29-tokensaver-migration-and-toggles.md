# Migrate TokenSaver skills and intercepts to AiDevHelpers, with on/off toggles

Branch from `wip`. Cross-repo: TokenSaver (`F:\aidevhelpers\TokenSaver`) is the source; this repo is the target. Per repo rules, branch each repo with the same name and push the target branch first.

Decisions (user, 2026-11-29):
- "Skills" = the instruction store plus a per-tool decision on TokenSaver MCP tools.
- Intercepts in scope: `ContextInterceptMiddleware`, `SimpleModelServerInterceptorService`, `DebuggerContextInterceptor`.
- Toggles live in the AiDevHelpers MCP config (`ConfigHelper` / `config_read` / `config_resolve`). TokenSaver reads them from there.
- Cutover is a hard move: delete from TokenSaver once it works here. No shims, no fallbacks.

## Inventory (TokenSaver)

Intercepts (`TokenSaver.Host/TokenSaver.MCP/Middleware`, `TokenSaver.Core/TokenSaver.CodeHelper/AutoWorkflow`):

| Item | What it does | Current toggle |
|---|---|---|
| `ContextInterceptMiddleware` (330 lines) | For allowlisted tools (`build_adaptive_context` only) cleans the `prompt` arg; optional draft-model guidance prefix; instruction injection | `contextBehavior.autoIntercept` (default on) and `codeHelper.autoEnabled` (default off) in `TokenSaverBehaviorConfig` |
| `SimpleModelServerInterceptorService` (504 lines) | Draft-model classification used by the middleware | `codeHelper.autoEnabled`, Calibration toggle |
| `DebuggerContextInterceptor` (111 lines) | Times every HTTP request, records debugger telemetry through `IDebuggerEventCapture` | none (always on) |

Skills / instruction store: `InstructionStoreService`, `InstructionCacheService`, `InstructionOptimizerService`, `InstructionAutoSplitter`, `InstructionManifest`, `InstructionSubDocParser`, `InstructionSyncResolver`, `GlobalInstructionCheck`, `FolderFileTable`, `InstructionTools` (`get_instruction`, `list_instructions`), plus their tests and `TokenSaver.Docs/docs/instruction-store-contract.md`.

TokenSaver tool classes (`Tools/*.cs`) to classify: AccuracyTest, AdaptiveContextLoader, AutoWorkflow, CodeHelper, ContextDiagnostics, DebuggerAnalysis, DevLoop, Help, IndexChange, LanguageHelper, LocalModelHelper, ManageConfig, ManagedProcess, SemanticIndex, Session, TokenEconomy, WslControl.

Target already has: `ConfigTools`, `FileEditTools`, `LintTools`, `ModelServerTools`, `ManagedProcessRegistry`, `ErrorTools`, `TerminalSessionTools`, `IdeTools` (debugger), `DebuggerControlService`. Overlaps are merge candidates, not copies.

## Units

Do each unit to done, check it, and commit before the next. No question about continuing.

### 0. Classify (read-only, produces a table in this file)
For every TokenSaver tool class and instruction-store type, mark: **move** (new home here), **merge** (target equivalent exists), **stay** (TokenSaver-specific: workspace index, context building, semantic grep, code index), or **drop**. Haiku subagents, read-only, one per area. Needs the user's sign-off on the table before unit 4.

### 1. Toggle schema in AiDevHelpers config
- Add an `intercepts` and `skills` section to the AiDevHelpers config (extend `ConfigHelper`; surface through `config_read` and `config_resolve`):
  `intercepts.contextClean`, `intercepts.draftGuidance`, `intercepts.debuggerTelemetry`, `skills.instructionStore`, and one flag per moved skill group.
- Resolution order: local repo config over global, per property (same rule as TokenSaver's `BehaviorConfigService`). Defaults: `contextClean` on, `draftGuidance` off, `debuggerTelemetry` on, `skills.*` on.
- Live reload without restart; a tool call to set a flag (extend `ConfigTools` or add `config_set`; read `ConfigTools.cs` first).
- Tests: resolution order, defaults, reload, invalid values. Docs: contract doc under `docs/Host-MCP`.

### 2. TokenSaver reads the toggles
- TokenSaver resolves the three intercept flags from the AiDevHelpers config (file read through the shared config path, no network call), replacing `contextBehavior.autoIntercept` and `codeHelper.autoEnabled` on the intercept path.
- Each intercept short-circuits to pass-through when its flag is off. Tests in `ContextInterceptMiddlewareTests` and `ContextInterceptRoutingTests` for on and off.
- Update `docs/Host-MCP/config-behavior-contract.md` and `ManageConfig` in the same change (public contract). Remove the replaced TokenSaver properties (hard move, no legacy read).

### 3. Move intercepts
- Port `ContextInterceptMiddleware` (with its `ContextCleanerService` dependency), the draft-model interceptor, and `DebuggerContextInterceptor` into `src/MCP` here, wired to the unit 1 toggles. Reuse `ModelServerHelper` for draft-model calls; reuse `DebuggerControlService` events instead of duplicating `IDebuggerEventCapture` where they overlap.
- Register in the MCP pipeline in TokenSaver's order (`Program.cs` ~lines 108 to 114: debugger telemetry before context intercept).
- Delete the three from TokenSaver and their registrations once target tests pass. Keep TokenSaver building.

### 4. Move skills (per unit 0 table)
- Instruction store: move services, `InstructionTools`, tests, and the contract doc; keep tool names stable for clients or record the rename in the changelog.
- Moved tool classes: one sub-unit each (move, merge, or drop), tests moved with them, `HelpTools` and `mcp-tools.md` updated.
- Each moved group gets its `skills.*` toggle; when off, the tools are not registered.

### 5. Clean up TokenSaver
- Remove dead code, config schema entries (`ConfigSchemaTemplates`), docs, VS extension settings (`SettingsViewModel`), `McpRegistrationCheckService` references.
- Update `TokenSaver/CLAUDE.md`, `AGENTS.md`, and global agent instructions that name moved tools.

### 6. Verify
- Full gate here; build and tests in TokenSaver. Exercise each toggle on and off from a real client (Claude Code over HTTP).
- Record every AiDevHelpers tool used in the dogfood log; log gaps.

## Risks
- `ContextInterceptMiddleware` buffers request bodies (25 MB cap); keep that bound when porting.
- Two MCP servers may briefly expose the same tool name to a client; delete in TokenSaver in the same release as the move.
- Users of `contextBehavior.autoIntercept` lose that setting on the hard move; note it in both changelogs.

## Open items
- Unit 0 table needs the user's sign-off.
- Whether `config_set` is a new tool or an extension of `ConfigTools` (decide in unit 1).
