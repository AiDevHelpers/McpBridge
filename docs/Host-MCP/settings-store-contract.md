# settings store contract

Toggles that turn the migrated intercepts and skills on or off, globally or per repo. Implemented in `src/Helpers/ConfigHelper/src/Settings/`; the tray Settings tab writes them; `config_resolve` and `config_read` read them.

## Keys and defaults
| Key | Default | Controls |
|---|---|---|
| `intercepts.contextClean` | on | Context-clean intercept on `build_adaptive_context` |
| `intercepts.draftGuidance` | off | Draft-model guidance prefix |
| `intercepts.debuggerTelemetry` | on | Per-tool-call timing into the debugger capture pipeline |
| `skills.instructionStore` | on | Instruction store tools |
| `skills.adaptiveContext` | on | `build_adaptive_context` (ported from AiDevHelpers without the segment index) |
| `skills.processTools` | on | `process_list` and `process_kill` |
| `skills.wslTools` | on | `wsl` tool |

No other keys are valid. An unknown key or a non-boolean value is reported as a problem and ignored.

## Files and merge order
- Global: `%ProgramData%\AiDevHelpers\config.json`.
- Repo: `<repo>\.aidevhelpers\config.json`, where `<repo>` is the folder of the `.sln` or `.csproj` the caller names.
- Per key, the later layer wins: default, then global, then repo. A repo can turn one intercept off without affecting other repos.
- The files are flat JSON objects of booleans, for example `{"intercepts.contextClean": false}`.

## Reading
- `config_resolve` with `kind: "Settings"` (and `solutionPath` or `projectPath`) returns `{ok, kind, globalPath, repoPath, settings: [{key, value, source}]}`. `source` is `default`, `global` or `repo`.
- `config_read` with `settings: true` returns the same settings plus `problems`, the messages for bad or unknown entries.
- Changes on disk apply on the next read; no restart is needed. A file is re-read when its last-write time changes.

## Writing
- Only the tray writes these files. MCP clients cannot change settings.
- The tray Settings tab writes the global file, or one repo's file. Each key is Inherit (removed from the file), On or Off.
- Writes go to a temp file in the same folder, then replace the target. A corrupt file is replaced by valid JSON that keeps its readable entries.

## Bad files
- Invalid JSON, or a root that is not an object: the whole file is ignored and a problem is reported. The defaults and the other layer still apply.
- Unknown keys and non-boolean values: only that entry is ignored and reported.
- An unreadable file (permissions, locked) is ignored and reported.

## Endpoint list (`ollama.endpoints`)

- A list, not a toggle. Each entry: `name` and `url` (both required, non-empty), `primary` (optional bool), `models` (optional string array). Invalid entries are reported and skipped.
- Resolution: a repo file that has the key replaces the global list entirely; otherwise the global list applies.
- Read by `SettingsResolver.OllamaEndpoints()`. It is not in the tray tab yet.

## Limits
- Scope and agent detection are not visible across servers. The settings reach AiDevHelpers only; AiDevHelpers reads nothing from here.
- The `skills.*` toggles are read when tools are registered, from the global file only: registration runs at startup with no repo, so a repo file cannot turn a skill off. The settings view still shows repo values. Turning one off or on needs a restart and no hot registration is built. Decided 2026-11-29: MCP clients do not reliably re-fetch tool lists on `notifications/tools/list_changed` (Claude Code support is recent and disputed; Cursor support is partial; Cowork and VS Code are unverified).

