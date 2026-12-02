# TokenSaver to AiDevHelpers migration: status

Status as of 2026-11-30. Source: `docs/plans/2026-11-29-tokensaver-migration-and-toggles.md`, the archived plans in `docs/plans/archived/`, and the commits merged into `wip` (`c930536`).

## Migrated into AiDevHelpers

| What | Where in AiDevHelpers | Commits or plan |
|---|---|---|
| Instruction store (InstructionStoreService, cache, optimizer, auto-splitter, manifest, sub-doc parser, sync resolver, global check, folder file table, InstructionTools) | `src/MCP/Core/src/Instructions/` | `8a83885`, `d1a1e8a` (unit 2a) |
| code_work core (plan, template skeleton, drafted writes, `code_work_start/continue/confirm/execute`, methods) | `src/Helpers/CodeWorkHelper` (`CodeWorkTools`) | `3610733`, `0b9f5f6`, `d6f2821`; plan `archived/2026-11-30-code-work-core-port.md` |
| Model server: `model_generate`, `model_chat`, `model_route` | `ModelServerTools` | `ad2012d`, `1f9d5e3`, `730e3db` |
| `clean_and_chat` | `ModelServerTools` | `c54b4fd` |
| `diff_summarize` | `DiffSummarizeTools` | `b957a5c` |
| `fix_code` (enable-analysis, format) | `FixCodeTools` | `70f0fa9` |
| `ide_list_snippets`, `ide_add_snippet`, `ide_complete_at` | IDE tools | `ce4222c`, `4e037a3`, `59a1e5e` |

Partly migrated:

- `build_adaptive_context`: the tool class `Context/AdaptiveContextTools.cs` exists, but the segment index is not ported. Its reply says so (`AdaptiveContextUnavailable`). Until the index lands, TokenSaver's copy is still the working one.

## Not migrated (still in TokenSaver)

Planned for AiDevHelpers, not started:

- **Settings store** (unit 1): done. Store, resolver, writer and tray tab are in `src/Helpers/ConfigHelper/src/Settings/`; contract in `docs/Host-MCP/settings-store-contract.md`.
- **Intercepts** (unit 3): `ContextInterceptMiddleware`, `SimpleModelServerInterceptorService`, `DebuggerContextInterceptor`. They must run after the tools they act on move.
- **Clean-up** (unit 4): delete the TokenSaver intercepts, config keys, tests, and the VS extension and `mcpServerProcess.ts` settings.

Tool classes with a decision from unit 0 but not yet moved (unit 2b onward):

| TokenSaver class | Decision | Target |
|---|---|---|
| AdaptiveContextLoader | move | AiDevHelpers (`build_adaptive_context` first) |
| AutoWorkflow | merge | CodeWorkTools; calibration to ConfigTools |
| CodeHelper | merge (`code_index` stays) | `edit_file` to FileEditTools; `manage_plan` to CodeWorkTools |
| DebuggerAnalysis | merge | ErrorTools |
| DevLoop | merge (`build_watch` is unique) | ContainerTools, DiffSummarizeTools, TestingTools, LintTools |
| LanguageHelper | merge | LintTools (`check_code`); FixCodeTools (`fix_code`, already ported) |
| LocalModelHelper | merge (partial) | ModelServerTools for `clean_and_chat` (done) and `list_ollama_endpoints`; context tools stay |
| ManageConfig | merge | ConfigTools |
| ManagedProcess | merge | ManagedProcessRegistry, exposed as tools |
| TokenEconomy | merge (partial) | ModelServerTools for `model_route` (done); budget and savings stay |
| WslControl | merge | WslTools (port `wsl_debug_setup`) |
| Instruction store | moved (unit 2a) | done |

Stay in TokenSaver, by decision: AccuracyTest (`agent_config`), ContextDiagnostics (`context_diag`), Help, IndexChange (`index_files_changed`), SemanticIndex (`index_repo`, `index_pause`, `index_status`, `semantic_grep`), Session (`session_snapshot`, `session_restore`).

Debugger tools the unit 0 table maps to AiDevHelpers `ide_*` tools (VS bridge path, standalone for `execute_step`): breakpoints, start and stop debugging, debug state and output, IDE launch and stop, bridge health, test results. These map by purpose and are not yet switched over.

## Open items

- The plan file's status table still says unit 2 is "Not started", but unit 2a is done in `8a83885` and `d1a1e8a`. Update the plan.
- `ide_kill_instance` must take `instancePid` before the `stop_ide` mapping (gate before unit 3). Status unverified.
- Hard move: the old `AutoIntercept` and `AutoEnabled` settings are lost in TokenSaver. Note this in both changelogs.
