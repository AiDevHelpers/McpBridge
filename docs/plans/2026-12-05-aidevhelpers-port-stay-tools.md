# Port AiDevHelpers "stay" tools to AiDevHelpers and drop the old packages

Follow-up to `docs/plans/2026-11-29-aidevhelpers-migration-and-toggles.md` (unit 4). That plan marked a set of AiDevHelpers tools as **stay**. The user decided (2026-12-05) to port them to AiDevHelpers libraries instead of dropping them, and that no AiDevHelpers host code may depend on the old `AiDevTools.AiDevHelpers.*` or `AiDevHelpers.AgentHelpers` 1.0.4-alpha packages.

## Goal

`AiDevHelpers.Host` builds and runs with no `AiDevTools.AiDevHelpers.*` package references and no `AiDevHelpers.AgentHelpers` 1.0.4-alpha reference. Every tool it still serves is implemented by AiDevHelpers libraries. The stay tools keep their names and behaviour unless a step below says otherwise.

## Current state (updated 2026-12-07)

- Unit A (inventory): done. The dependency result is in "Unit A result" below; the table above names a target and step for every row.
- Unit B: tools wired (2026-12-06). `SemanticQualitySelfTest` moved to unit C.
- Unit C: sessions and savings tools done earlier. `agent_config` done, including the `test` action (accuracy report on the draft model; scanner and scorer under `src/MCP/Core/src/Accuracy/`). Deviations from AiDevHelpers: the scanner takes the first N cases in file order (no random shuffle), and it does not read `.gitignore`. The SimpleModelServer half is committed on branch `aidevhelpers-port-agent-config` (672180f, local only, not pushed). `set_agent_preference` and `register_mcp_providers` are done (server key `aidevhelpers`, port from `McpPortSettings`, no bearer token). `build_concise_context`, `context_hygiene` and `context_diag` are deferred: they read the workspace index (`context.db`), and that index service is being built in the VS SDK API codemap chat work, not in this port.
- Units D to G: not started beyond the session and help tools already wired.

- Host `AiDevHelpers.MCP.csproj` references 15 `AiDevTools.AiDevHelpers.*` packages (1.0.4-alpha and 1.0.6-alpha) and `AiDevHelpers.AgentHelpers` 1.0.4-alpha.
- Unit 4 removed the intercept middleware, the debugger interceptor, `SimpleModelServerInterceptorService`, their tests and their wiring, in worktree `F:\aidevhelpers\AiDevHelpers-wt\unit4-cleanup` (branch `unit4-aidevhelpers-cleanup`). That work is uncommitted and does not build yet, because the packages above cannot be restored.
- The local package feed `F:\aidevhelpers\nuget-packages` holds only Common 1.0.6-alpha packages. Nothing was packed into it.

## Stay tools to port

Sizes are line counts of the AiDevHelpers host tool file.

| AiDevHelpers tool(s) | Host file (lines) | Core/Common services it uses | AiDevHelpers target |
|---|---|---|---|
| `agent_config` | `AccuracyTestTools.cs` (281) | per-agent prompt and temperature settings | new `AgentConfigTools` |
| `context_diag` | `ContextDiagnosticsTools.cs` (494) | ContextHelper pipeline, Pipeline stages | new `ContextDiagTools` on the ported ContextHelper (unit 3b) |
| `help` | `HelpTools.cs` (77) | AiDevHelpers tool registry | new `HelpTools` built from AiDevHelpers' own tool list |
| `index_files_changed` | `IndexChangeTools.cs` (53) | `WorkspaceIndexService` | new `SemanticIndexTools` (step B) |
| `index_repo`, `index_pause`, `index_status`, `semantic_grep` | `SemanticIndexTools.cs` (349) | `WorkspaceIndexService` (760 lines), `SemanticSearchService`, `SemanticIndexBackgroundTrigger`, `SemanticQualitySelfTest` | `SemanticIndexTools` (step B) |
| `session_snapshot`, `session_restore` | `SessionTools.cs` (144) | context blobs under `.aidevhelpers\sessions` | `SessionTools` (step C) |
| `token_budget`, `token_savings_report`, `worth_keeping` | `TokenEconomyTools.cs` (173) | `SavingsTracker` (138), `TokenSavingsEntity` | `TokenEconomyTools` (step D) |
| `build_concise_context`, `context_hygiene`, `set_agent_preference`, `register_mcp_providers`, `clean_and_chat` (partial), `list_ollama_endpoints` (partial) | `LocalModelHelperTools.cs` (697) | `BuildConciseContextPrompt`, `ContextHygieneReport`, Ollama registry | split: context tools to `ContextDiagTools` (step C); Ollama tools to `ModelServerTools` (step E) |
| `model_route` (partial) | `TokenEconomyTools.cs` | model routing | `ModelServerTools` (already has `model_route`; keep one) |
| `adaptive` set (`build_adaptive_context`, `analyze_context_segmentation`, `record_context_session`) | `AdaptiveContextLoaderTools.cs` (296) | segment index | `build_adaptive_context` already runs in AiDevHelpers (unit 2). The two segment tools were dropped in 2b-E and stay dropped. |

Record each tool's decision (port, merge or drop) in the table above before its step starts. Any change to the table is a plan change: stop and ask.

### Unit A result (2026-12-05)

Dependencies from each host tool's constructor (read-only, AiDevHelpers worktree `unit4-cleanup`). Not traced: database tables for `agent_config` and `build_concise_context`/`context_hygiene`, and the Ollama call sites inside the Core services (only the types were read).

- `agent_config` (`AccuracyTestTools`): `WorkspaceCodeScanner`, `AccuracyTestService`, `AgentConfigService`, `WorkspaceConfigManager`, `WorkspaceRootSessionResolver`. I/O: workspace files; agent config store (location not traced).
- `context_diag` (`ContextDiagnosticsTools`): `ContextCleanerService`, `ContextPipelineService`, `FolderTreeManager`, `WorkspaceConfigManager`, `RetrievalCalibrationService`, `IndexSelfTest`, `SemanticQualitySelfTest`, `WorkspaceRootSessionResolver`. I/O: workspace files; Ollama (through the semantic relevance stage, which step B ports).
- `help` (`HelpTools`): `McpContextService`. No I/O. Port in step D.
- `index_files_changed` (`IndexChangeTools`): `WorkspaceIndexService`, `IndexChangeBuffer`, `WorkspaceRootSessionResolver`, `IOptions<AiDevHelpersConfig>`. I/O: workspace files; index store.
- `index_repo`, `index_pause`, `index_status`, `semantic_grep` (`SemanticIndexTools`): `IConditionalRetrievalService`, `IOptions<AiDevHelpersConfig>`, `WorkspaceRootSessionResolver`, `SemanticIndexBackgroundTrigger`. Core: `WorkspaceIndexService` (760 lines), `SemanticSearchService` (69 lines, embeddings). I/O: workspace files; index files; Ollama.
- `session_snapshot`, `session_restore` (`SessionTools`): `IDistillationService`, `IOptions<AiDevHelpersConfig>`, `WorkspaceRootSessionResolver`. I/O: `.aidevhelpers\sessions` files.
- `token_budget`, `token_savings_report`, `worth_keeping`, `model_route` (`TokenEconomyTools`): `IDistillationService`, `ISavingsTracker`, `ModelRouteResolver`, `OllamaService`, `IOptions<AiDevHelpersConfig>`, `WorkspaceRootSessionResolver`. I/O: database (`TokenSavingsEntity`, via `SavingsTracker`); Ollama. Step D (savings) and step E (`model_route`).
- Context tools in `LocalModelHelperTools` (697 lines): `build_concise_context`, `context_hygiene`, `set_agent_preference`, `register_mcp_providers` need `ContextCleanerService`, `ContextPipelineService`, `BehaviorConfigService`, `WorkspaceConfigManager`, `InstructionStoreService`, `AiProviderConfigService`, `OllamaEndpointRegistry`, `OllamaService`, `AgentAdapterRegistry`, `DeferredNotificationService`, `McpContextService`, `ICallerDetectionService`, `IHttpContextAccessor`. I/O: `.aidevhelpers` files; Ollama. `clean_and_chat` and `list_ollama_endpoints` are already ported (see the status doc), so only the four context tools remain. Step C.

Gate check: every row names a target and a step. The two items that needed a decision before step C (`agent_config` storage, `context_hygiene` report) are resolved as decisions 5 and 6.

## Units

Each unit: finish, run its gate, commit, then the next unit. Units B to E depend on A. Unit F needs B to E. Do not reorder.

### A. Inventory and mapping (read-only)
- For each stay tool: list the Core and Common types it calls, the database tables it reads or writes, and any Ollama or file-system dependency.
- Write the result into this file's table. Commit. No code changes.
- Gate: the table names an AiDevHelpers target and a step for every row.

### B. Semantic index
- Port `WorkspaceIndexService`, `SemanticSearchService`, `SemanticIndexBackgroundTrigger` and the index data they use into AiDevHelpers. Embedding calls go through `ModelServerTools` / the existing Ollama path, not a new client.
- Tools: `index_repo`, `index_pause`, `index_status`, `semantic_grep`, `index_files_changed`.
- `SemanticQualitySelfTest` is ported in unit C with `context_diag` (decision 4), not here.
- Gate: unit tests for index build, incremental change and search on a fixture repo; `semantic_grep` returns hits for a known symbol.

### C. Sessions and context diagnostics
- Port session snapshot and restore (`.aidevhelpers\sessions` becomes the AiDevHelpers session folder; keep the file format or document the change).
- Port `context_diag`, `agent_config`, and the context tools from `LocalModelHelperTools` (`build_concise_context`, `context_hygiene`, `set_agent_preference`, `register_mcp_providers`).
- Gate: tests for snapshot round-trip and restore; diagnostics output compared with the AiDevHelpers output on one fixture.

### D. Token economy and help
- Port `SavingsTracker` and the savings table. AiDevHelpers has no savings store today. Confirm the database approach with the user before writing the schema (open item 1).
- Port `token_budget`, `token_savings_report`, `worth_keeping`.
- Port `help` from AiDevHelpers' own tool registry (no AiDevHelpers list).
- Gate: a savings write is read back by `token_savings_report`; `help` lists every tool registered by the host.

### E. Ollama and model tools
- Port `list_ollama_endpoints` and `clean_and_chat` into `ModelServerTools`. Keep one `model_route`.
- Gate: existing `ModelServerTools` tests pass; the two tools answer on a live Ollama endpoint (check, do not assume).

### F. Drop the old packages
- In `AiDevHelpers.MCP.csproj` and the test project: remove every `AiDevTools.AiDevHelpers.*` and `AiDevHelpers.AgentHelpers` 1.0.4-alpha reference. Add AiDevHelpers project or package references in their place (`ProjectReference` to the AiDevHelpers source, or a published AiDevHelpers package with a current version: decide in step F, record the choice).
- Remove AiDevHelpers's `Common` 1.0.6-alpha references too. Use the AiDevHelpers equivalents (`ContextCleanerService` is already ported in unit 3b).
- Delete the AiDevHelpers copies of every tool and service moved in B to E.
- Gate (decision 3: AiDevHelpers archived, no build against AiDevHelpers): `grep` finds no `AiDevTools.AiDevHelpers` or `AgentHelpers` reference in any `*.csproj` of the AiDevHelpers repo; `dotnet test` on the AiDevHelpers solution passes.

### G. Cut-over
- Follows the existing rule: AiDevHelpers branch first (already on `wip`), then AiDevHelpers. Changelog entry in both repos.
- Real-client check (Claude Code over HTTP): each moved tool called once, plus the intercept toggles from unit 4. Record results. This check cannot run in this session; ask the user to run it or to give a client.

## Decisions (user, 2026-12-05)

1. Savings store (step D): reuse an existing AiDevHelpers store. No new database file.
2. Embeddings (step B): Ollama at `http://localhost:11435`, the AiDevHelpers default, through the existing Ollama path.
3. Everything is ported and AiDevHelpers is archived. This replaces step F's reference question: AiDevHelpers does not keep a build against AiDevHelpers. Step F becomes "port complete, AiDevHelpers archived". Step G becomes the archive step plus the changelog and the real-client check.
4. `SemanticQualitySelfTest` (step B): port it, with `context_diag` (it is called there, not at startup). Open item 1 is closed.
5. `agent_config` storage (step C): the settings files (global and repo), like the other AiDevHelpers settings. Not a database table. Revised 2026-12-07 (user answer "Both"): settings files are the source of truth, and `update` also pushes the change to the running model server's `/admin/config`. Needs a SimpleModelServer change so it loads the settings at start. The user confirmed (2026-12-07) that this SimpleModelServer change is part of this port, in step C. It lands in that repo (`F:\aidevhelpers\SimpleModelServer`) on a branch from the same base, per its own rules.
6. `context_hygiene` report (step C): keep it, ported to `ContextDiagTools`.
7. Push: local `wip` stays local until the user says push. Origin `wip` is at the earlier pushes; nothing new is pushed.
8. `RetrievalCalibrationService` and `IndexSelfTest` (step C, `context_diag`): port both (answer 2026-12-07).
9. Savings store (step D): new tables in the existing AiDevDb SQLite database (answer 2026-12-07). This resolves the store question in decision 1.
10. `agent_config` source of truth (step C): the SimpleModelServer config file. The AiDevHelpers settings file is not used for agent prompts (answer 2026-12-07). Supersedes the storage wording in decision 5.
11. Config write failure (SimpleModelServer, commit 672180f): keep the in-memory change and return `persist_failed` (500) (answer 2026-12-07).

Steps B (tools wired 2026-12-06, db-5-tools and db-5-followups), C, D, E, F and G are not started beyond B's tools. The `SemanticQualitySelfTest` port (decision 4) and the sessions/savings wiring remain.

## Open items

1. `SemanticQualitySelfTest`: port or drop (step B). Not yet decided.
2. Dropped earlier and still dropped: `calibration`, `manage_plan status`, segment index tools (see the 2026-11-29 plan).

## Verification

- Each unit's gate above. Full gate in AiDevHelpers before its merge (`.claude/reference/full-gate.md`).
- No `AiDevTools.AiDevHelpers` or `AiDevHelpers.AgentHelpers` 1.0.4-alpha references remain in the AiDevHelpers repo after step F.
- Real-client check at G, recorded in this file.
