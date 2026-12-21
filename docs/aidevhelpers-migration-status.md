# AiDevHelpers to AiDevHelpers migration: status

Status as of 2026-12-05. Source: `docs/plans/2026-11-29-aidevhelpers-migration-and-toggles.md` (the plan and its 2b decisions), the archived plans in `docs/plans/archived/`, and the commits merged into `wip`.

## Migrated into AiDevHelpers

| What | Where in AiDevHelpers | Commits or plan |
|---|---|---|
| Settings store (global and repo files, resolver, writer, tray tab) | `src/Helpers/ConfigHelper/src/Settings/` | unit 1; `docs/Host-MCP/settings-store-contract.md` |
| Instruction store (InstructionStoreService, cache, optimizer, auto-splitter, manifest, sub-doc parser, sync resolver, global check, folder file table, InstructionTools) | `src/MCP/Core/src/Instructions/` | `8a83885`, `d1a1e8a` (unit 2a) |
| Ollama endpoints: `ollama.endpoints` setting, registry, health monitor, `list_ollama_endpoints` | `ModelServerHelper`, `OllamaHealthService` | unit 2b-1 |
| code_work core (plan, template skeleton, drafted writes, `code_work_start/continue/confirm/execute`, methods) | `src/Helpers/CodeWorkHelper` (`CodeWorkTools`) | `3610733`, `0b9f5f6`, `d6f2821`; plan `archived/2026-11-30-code-work-core-port.md` |
| Model server: `model_generate`, `model_chat`, `model_route`, `clean_and_chat` | `ModelServerTools` | `ad2012d`, `1f9d5e3`, `730e3db`, `c54b4fd` |
| `diff_summarize` | `DiffSummarizeTools` | `b957a5c` |
| `fix_code` (enable-analysis, format) | `FixCodeTools` | `70f0fa9` |
| `edit_file` (as `file_edit`) | `FileEditTools` | unit 2b |
| `check_code` (as `lint_check`), `lint_fix` | `LintTools` | unit 2b |
| `process_list`, `process_kill` | `ManagedProcessTools` | unit 2b; gated by `skills.processTools` |
| `run_tests`, `build_watch`, `container`, `wsl` | `TestingTools`, `ErrorTools`, `ContainerTools`, `WslTools` | unit 2b; `wsl` gated by `skills.wslTools` |
| `self_test_run_all` | `SelfTestTools` | unit 2b |
| `ide_list_snippets`, `ide_add_snippet`, `ide_complete_at` | IDE tools | `ce4222c`, `4e037a3`, `59a1e5e` |
| `build_adaptive_context` | `Context/AdaptiveContextTools.cs` | unit 2b; gated by `skills.adaptiveContext`; no segment index |
| Config reads: `config_read` with `settings: true`, `config_resolve` with kind `Settings` (covers AiDevHelpers `manage_config` get) | `ConfigTools` | unit 2b-C |

## Partly migrated

- `build_adaptive_context`: the segment index is not ported. Its reply says so (`AdaptiveContextUnavailable`). The segment-index tools (`analyze_context_segmentation`, `record_context_session`) were dropped, not ported.
- Context-clean intercept (unit 3b): a call-tool filter cleans the `prompt` of `build_adaptive_context` when `intercepts.contextClean` is on, then adds the task-type instruction doc. The cleaner pipeline is ported without its semantic relevance stage (Ollama embeddings) and without the calibration service; those stay in AiDevHelpers until a later unit decides them. The advisory draft-model step is unit 3d.
- Skill toggles (`skills.*`) gate tool registration at startup, from the global file only. The tray "restart pending" notice is not built.

## Dropped (decided 2026-12-05, without asking, per the user's instruction)

- `calibration` (AiDevHelpers auto-workflow weights): no AiDevHelpers consumer. Its stats are lost.
- `manage_plan`: its `create` builds a plan from a prompt with AiDevHelpers's planner, which AiDevHelpers does not have. `execute` maps to `code_work_execute`; `status` is lost.
- `analyze_context_segmentation`, `record_context_session`: they read the segment index, which is not ported.

## Not migrated (still in AiDevHelpers)

- Debugger telemetry (unit 3c): a call-tool filter records one debugger event per MCP tool call (name, client, duration, error result or exception) when `intercepts.debuggerTelemetry` is on. Events carry a sequence number; `get_debug_events` takes `sinceSeq` as a cursor. The SSE and metrics HTTP endpoints are dropped (no consumers; they would expose the capture store without auth). AiDevHelpers's JSONL log writer is dropped: nothing reads those files.
- Draft-model interceptor (unit 3d): `SimpleModelServerInterceptorService` ported to `src/MCP/Core/src/SimpleModelInterceptor/`. Classification and the patch-applying write path both come across, as the user chose. The draft model is the configured model server (`ModelServerAddress`, `POST /api/generate`, model `HelperModel`), not Ollama. A call-tool filter runs after context cleaning on `build_adaptive_context` when `intercepts.draftGuidance` is on (default off) and prefixes deferred prompts. Fix found along the way: the context-clean stages had no `HttpClient` in DI, so `build_adaptive_context` would have thrown; the model-server client is now registered. Open: the write path has no callers in AiDevHelpers, and the patch engine's index refresh is a no-op here.
- **Debugger analysis** (unit 2b-B, deferred to unit 3 by user choice): `get_captured_problems`, `get_problems_by_file`, `get_problems_by_severity`, `get_problem_summary`, `get_debug_events`, `get_high_priority_issues`, `clear_all_diagnostics`. They read the debugger capture pipeline.
- **Intercepts** (unit 3): done in AiDevHelpers (3b, 3c, 3d). AiDevHelpers's copies are removed in unit 4.
- **Clean-up** (unit 4): in progress and blocked. The intercept removal is uncommitted in `F:\aidevhelpers\AiDevHelpers-wt\unit4-cleanup` and does not build until the old AiDevHelpers packages are replaced. Still to do: config keys, tests, the VS extension, `mcpServerProcess.ts` settings, changelogs in both repos.
- **Stay tools, now to be ported** (decided 2026-12-05; no longer "stay"): AccuracyTest (`agent_config`), ContextDiagnostics (`context_diag`), Help, IndexChange (`index_files_changed`), SemanticIndex (`index_repo`, `index_pause`, `index_status`, `semantic_grep`), Session (`session_snapshot`, `session_restore`), the context and token-economy tools, and `code_index`. Plan: `docs/plans/2026-12-05-aidevhelpers-port-stay-tools.md`. AiDevHelpers is archived after the port.

Debugger tools the unit 0 table maps to AiDevHelpers `ide_*` tools (VS bridge path, standalone for `execute_step`): breakpoints, start and stop debugging, debug state and output, IDE launch and stop, bridge health, test results. These map by purpose and are not yet switched over.

## Open items

- `ide_kill_instance` must take `instancePid` before the `stop_ide` mapping (gate before unit 3). Status unverified.
- The `mcp-tools.md` rows for ported tools are in; the tray restart notice is not.
- Hard move: the old `AutoIntercept` and `AutoEnabled` settings are lost in AiDevHelpers. Note this in both changelogs.
- Setup: `git submodule update --init --recursive` (IdeHelpers has a nested ProcessHelpers submodule).
