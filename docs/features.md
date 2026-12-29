# Features

What McpBridge does, by area. Tool names, arguments and limits are in [ide-bridge.md](ide-bridge.md).

## IDE control (Visual Studio and VS Code)

- One set of `ide_*` tools works in both IDEs; the reply's `ide` field says which handled it.
- Routing to the right IDE window by solution, `ide` or `instancePid`, with a stored `preferredIde` to break ties.
- List, launch, save-and-kill and reset IDE instances; health checks and a watchdog on each bridge.
- Launch is elevated only for solutions that need administrator rights.
- Build, clean, publish, tests, build diagnostics, format and code cleanup.
- Debugging: start and stop, breakpoints, stepping, locals, evaluate, watches.
- Navigation: open documents, go to definition, find references.
- Output panes and named output channels; bookmarks (Visual Studio).

## Files and model server (no IDE needed)

- `file_edit`: apply, insert, delete, rename and rollback text edits inside a workspace root, with a byte-exact backup before every write, an atomic write and the file's BOM kept. On a VisualStudio or VsCode toolset path, apply, insert and delete run through the IDE bridge. See [Host-MCP/file-edit-contract.md](Host-MCP/file-edit-contract.md).
- Toolset paths: a repo runs on `VisualStudio`, `VsCode` or `Standalone`. `preferredIde` in `.claude/aidevhelpers.json` wins over `toolsetPath` in `.aidevhelpers/settings.json`. The server's `AllowedToolsetPaths` is the ceiling; when empty, only the IDE paths are allowed. A session locks to the repo of its first call that finds one, and a call that names a different repo (`root` or `solutionPath`) re-locks it. See [Host-MCP/toolset-path-contract.md](Host-MCP/toolset-path-contract.md).
- `model_server_status`, `model_server_capacity`: read the SimpleModelServer router over HTTP (loopback only), on every toolset path. See [Host-MCP/model-server-contract.md](Host-MCP/model-server-contract.md).
- `container`: logs, start, stop, restart and exec on a Docker or Podman container, with JSON results and a 20,000-character output cap. See [Host-MCP/container-contract.md](Host-MCP/container-contract.md).
- `model_generate`, `model_chat`, `clean_and_chat`, `model_route`: generate and chat on the router. A model type (`ModelServer:ModelTypes`) picks a router model or hands the request back to chat (`handoff`). See [Host-MCP/model-generate-contract.md](Host-MCP/model-generate-contract.md).
- `diff_summarize`: per-file added and deleted lines and totals for a git diff. With a model type it adds a summary; without one, stats only.
- `fix_code`: `enable-analysis` writes a managed IDE0005 block into the repo's `.editorconfig` (backed up, plan unless confirmed). `format` formats the document Visual Studio has active. Other fixes name their existing tools.
- `code_work_start`, `code_work_continue`, `code_work_confirm`, `code_work_execute`: a plan of files, created from Visual Studio item templates, then drafted by the local model (or handed to chat for a difficult step) and written only after confirm. Off unless `CodeWork:Enabled` is set. Sessions live in `.aidevhelpers/code-work`.
- `ide_list_snippets`, `ide_add_snippet`: list Visual Studio code snippets, and add one the calling AI drafted (confirm writes it; it never overwrites).
- `ide_complete_at`: completion candidates at a file position from Visual Studio's open workspace (Visual Studio only; VS Code has no handler yet).

- `wsl`: WSL distro status and health, `run` a bash command line in a distro, and `debug_setup` for a debug launch config (writes `.vscode/launch.json` only when absent). See [Host-MCP/wsl-contract.md](Host-MCP/wsl-contract.md).

## Terminal sessions

- `terminal_session`: visible Windows Terminal tabs or headless service-account sessions, with elevated sessions. See [terminal-session-contract.md](terminal-session-contract.md).
- `script_run`: runs `.ps1`, `.cmd`, `.bat`, `.sh`, `.py` and `.js` with the matching interpreter, with timeouts, no-output stops and repeat-failure advice.
- `tool_install`: two-step winget install of missing interpreters, with user approval.

## Elevated scripts

- Script Helper broker (`scripthelper`): runs scripts from a repo's approved `.elevated.json` allowlist, with fingerprint and approval checks, through `run_elevated_script`.
- Repo setup scan for projects and scripts that need administrator rights.
- Chat-first approvals: `scripthelper setup tools` is refused before UAC unless the yes was given in chat; `repo-setup`, terminals and rules refuse console questions and say to ask in chat.
- Built-in allow list: on start the MCP creates `~/.claude/settings.json` with `permissions.allow` for the safe tools `self_test_run_all`, `self_test_list`, `self_test_read`, `test_failures`, `git_status` and `git_diff`, only if the file does not exist. An existing file is never changed. Every other tool, including individual self tests, keeps asking.
- Workloads: `workload_list`, `workload_check`, and `workload_install_plan`/`workload_install_confirm`, installed through the elevated helper from a pinned table (`scripts/workload-install.sha256`).

## Source control and CI

- `git_status` and `git_diff` run at once; every write goes through `git_plan` then `git_confirm` with a single-use token.
- Repo rules block commits and pushes on protected branches and bad branch names.
- `pr_checks` and `ci_failure` read pull request checks and failed CI logs through `gh`.
- `gh_pr`, `gh_issue`, `gh_run`, `gh_workflow`, `gh_release`, `gh_repo`, `gh_label` and `gh_search` read GitHub through `gh` (one tool per group, an `action` parameter, fixed arguments, bounded output).
- `git_plan` (with `tool: gh`) and `git_confirm` write to GitHub in two steps, like git writes: pull requests, issues, runs, workflows, releases, repo description and topics, and labels. The repo's rules apply, and each git_confirm needs the person's approval.

## Build, test and quality

- Gate: `gate_plan` and `gate_run` run the repo's full or lite gate. `gate_run` updates NuGet packages one commit at a time and reverts them when checks fail (see docs/ide-bridge.md, Gate runs).
- Tests: `test_affected`, `test_watch`, `test_failures`, `test_coverage`, `live_test_start`, and `test_hosts_list`/`test_hosts_stop` for stray test hosts.
- Lint: `lint_check`.
- Localization: `string_scan`, `resx_check`, `localization_sync_check`, `localization_sync`, `localization_extract`, `localization_culture_check`, `localization_pseudo`, `localization_translate`.
- Packages: `package_check`, `package_restore`, `package_outdated`; `package_update_plan`/`package_update_confirm` update NuGet packages (through Visual Studio, opened when needed, or `dotnet` for VS Code).
- Errors: `error_ingest`, `error_list`, `error_snapshot`, `error_changes` with suppression.
- Diagnostics: `dotnet_diag` wraps dotnet-dump, stack, counters, gcdump, trace and symbol.
- Build environment: `build_env` lists Visual Studio installs with MSBuild and VSSDK targets.
- Projects: `project_types_list`, `project_audit`, `project_fix_plan`/`confirm`, `project_add_plan`/`confirm`, `project_add_test_plan`/`confirm`. Standards in `.aidevhelpers/project-standards.json`. With no pinned Test SDK or runner, the test-project plan asks the user in chat for the version. Template options (`templateOptions`) are validated against `dotnet new <template> --help`. A template whose workload is missing gets the workload install in the same plan (its own yes); a template nobody provides asks the user for a source (`template_install_plan`/`template_install_confirm`).

## Configuration and extensions

- `config_resolve` and `config_read`: real paths for launch, app and solution settings, with secrets redacted.
- Extensions: list, describe and add VS Code and Visual Studio extensions (adds are two-step; a Visual Studio add goes through the bridge and applies after Visual Studio closes; its approval prompt shows the extension's name and description and offers only Allow or Deny, for that one call); workspace setup for C# Dev Kit.
- Layered settings: global, repo `.aidevhelpers/config.json`, per-user `user.json`.
- Plan review request template (`review.requestTemplate`), global only: the text the review model receives. It takes four placeholders, `{0}` the review prompt, `{1}` the unit number, `{2}` the unit title and `{3}` the unit body; all four are required, and the Config page refuses a template without them. Blank or unchanged uses the default, which is shown on the page.
- Plan review prompt (`review.prompt`): set in the global settings file (the tray Config page); a non-blank value in the repo's `.aidevhelpers/config.json` overrides it. Default: "Review the plan unit for: correctness (wrong logic, wrong assumptions, unhandled edge cases); missing or weak tests (name each missing test, and any test that would still pass if the change were wrong); unclear or risky steps (ambiguous wording, wrong order, destructive or hard-to-undo actions, no rollback path); questions only the user can answer (decisions the plan does not settle; do not ask about anything the plan or code already answers)." The Config page shows the default when the value is unset and saves nothing when it is left unchanged. The plan review runs on `codeWork.difficultModelType` (default `calling-ai`). A review is recorded with a hash of the prompt and the unit's body; start is refused until the unit is reviewed again if either changes.
- Implementation plan prompt (`plan.implementationPrompt`) and implementation review prompt (`plan.implementationReviewPrompt`): set globally (the tray Config page) or per repo in `.aidevhelpers/config.json`; a non-blank repo value wins. The default implementation prompt quotes the plan format PlanDocument reads (`## Units`, `### Unit N: Title`, `Status: pending`, `- [ ]` steps). `plan` `convert` sends the approved plan with the implementation prompt to the difficult model and saves the reply as `docs/plans/converted-<name>.md`. A chat type hands off first and takes the reply back as findings.
- Planner step: `plan` `range` counts the units in the converted plan and reports `do units 1 to N`. It starts nothing; the person says when to run.
- Re-review limit (`plan.reviewRecheckLimit`): 1 to 10, default 4, global with a per-repo override; a value that does not parse is ignored. `plan` `recheck` counts one re-review pass per review stage (`plan` or `implementation`) and, past the limit, asks whether to keep looping. A yes sends `resetLoop`, which restarts that stage's count, but only after a problem context entry was added (`plan` `context`, `stage` problem). `plan` `context` writes a goal entry (required before the first review, and carried into each review request) or a problem entry (the flagged areas) to `docs/plans/context-<name>.md`. Review questions are asked as a form, answers are folded into the plan, and changed sections are re-reviewed; a stage with no open findings or questions moves on without a go-ahead. The form and the fold-in are the calling AI's steps; the server enforces the pass count.
- Plan orchestrator model type (`plan.orchestratorModelType`), global only: set on the tray Config page; the model type that runs each plan unit as its task orchestrator. The default `plan-orchestrator` is a chat type for `haiku` (the alias always means the latest Haiku); override it in `modelServer.modelTypes`. It must be a chat type. A stuck orchestrator's question goes to `codeWork.difficultModelType` through `plan` `consult`.
- Concurrent plan units (`plan.maxConcurrentUnits`), global only: set on the tray Config page with a dropdown of 1 to 8; the number of plan units that may run at the same time. The default is 4. It is stored as text, so `"6"` is 6; any other value, a JSON number included, counts as 4. The server reads it when it starts.
- Plan units side by side: `plan` `review` with unit 0 asks the difficult model which units must finish before each other unit can start. `next` then returns every unit that is ready, up to the limit above. Without that review, or after a unit's text changes, units run in order.

## Server operations

- `server_control_set` and `server_control_status` pause, close and resume every server for an update.
- `self_test_list` and `self_test_read` expose each helper's self-test. See [self_test.md](self_test.md).
- `AiDevHelpers.MCP.Http` serves the same tools over streamable HTTP on `127.0.0.1` for several clients at once: bearer token, Host and Origin checks, stateful sessions, `/healthz`. See [mcp-http-clients.md](mcp-http-clients.md).
- Dangerous tools have a danger level (Low, High, Critical). Over HTTP the tray asks for every High and Critical call, and for a Low call only when it touches a path outside the person's folders. Every tool takes an optional `reason`, required for High and Critical; the tray dialog shows the level, action, container and reason. See [ide-bridge.md](ide-bridge.md#danger-levels-and-the-reason-argument).
- The tray's IDE Instances tab lists running Visual Studio and VS Code instances with their repo, branch, path, start time and user. It is read-only.
- The tray's Config tab has an editable global settings form (including the review prompt) that saves to the global settings file. Secret values are masked.
- The tray reports the HTTP MCP's connection state (Connected, Reconnecting, Disconnected, with a reason) and the `AiDevHelpers` service state. It only sends the token to the process that owns the MCP port. See [mcp-http-clients.md](mcp-http-clients.md).

## Timers (MCP Core)

- `timer_start`, `timer_cancel`, `timer_list` (category `timers`): a timer fires once or repeats and queues a message for the calling session. Up to 20 per session and 200 in total; 1 to 1800 seconds.
- Idle sessions drop their timers after 30 minutes by default; a timer may set `idleTtlMinutes` up to 1440.
- Clients that declared the `io.modelcontextprotocol/events` extension get `events/list`, `events/poll` (cursor replay) and `events/stream` (events, heartbeats, a final result at the maximum age) for `timers.fired`. Other clients get -32601.
- Clients without the extension get a logging notification when a timer fires, and read the events with `timer_list`.
- Timers are kept in memory: a server restart drops them. See [self_test.md](self_test.md) and `src/MCP/Core/src/SelfTest.md`.

## Packaging and CI

- Bridge, MCP.Core and the packable helpers publish to GitHub Packages on a `v*` tag.
- Pull requests to `main` and `dev` run `build`, then `test` and `vs-vsix` (which reuse the build output), and `vscode-extension`.
