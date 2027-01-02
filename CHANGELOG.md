# Changelog

## Claude Code stop hook (unreleased)

- On the first call from Claude Code, the HTTP server installs `no-continue-question.js` into `~/.claude/hooks` and registers it as a Stop hook in `~/.claude/settings.json` (a `.bak` copy is kept). It needs `node` on the server's PATH. It rejects a turn that ends by asking whether to continue a plan.
- It also rejects a turn that ends on a list of work still left.
- It installs once: removing it later is kept. A newer server updates the hook file. `node scripts/install-hooks.js remove` removes it.

## Diagnostics logs and installer plugins (unreleased)

- Approval decisions are logged to `%ProgramData%\AiDevHelpers\logs\approvals.log`: approved, denied, refused (no channel or no reason), no reply, timed out, or error. The log holds the tool and reason, not the arguments.
- IDE routing, launch, health, bridge calls and `file_edit` outcomes are logged to `ide-diagnostics.log` in the same folder.
- Each Visual Studio instance writes its bridge to `vs-bridge-<pid>.log`: connections, requests with their caller, action start and elapsed time, UI-thread timeouts, failures and stop requests.
- Git, `file_edit`, `git_confirm` and approval timings are logged to `call-timing.log`.
- `run_tests` (Visual Studio) waits up to `waitSeconds` (default 20) for the run. A longer run returns `status` `running`; read the outcome with `get_test_results`.
- `file_edit` has a `create` action: it writes a new file from `content` and refuses a file that exists.
- The installer bundles the sample plugins Notes 1.1.0, NotesReport 1.0.0 and Cookbook 1.0.0 in `Plugins\<Name>\` beside the program. Setup replaces that folder on every install, so an upgrade leaves no file from the older version.
- Fixed: a tool reply with `"ok": false` is marked as an error, except for the negative answers named in `CallToolStages`.

## Plugins (unreleased)

- The HTTP server loads plugins from the `Plugins` folder beside it, from `%ProgramData%\AiDevHelpers\plugins\user` (trusted by manifest hash) and from dev folders. A plugin runs only with a policy entry; `/healthz` lists each one.
- `AiDevHelpers.Host.exe plugins list|enable|disable|trust|remove|dev` manages them. Changes need an elevated terminal. Restart the server to apply.
- Dev folders (`plugins dev add <folder>`, the folder that holds `<Name>\` plugin folders): code there runs in the server at start without a hash pin from you, so add only folders you build into yourself. Their tools always ask. `plugin.xml` hashes must match each rebuild.
- The `help` tool lists each plugin and its state, and the tray approval window names the plugin a tool belongs to.
- Three unexpected tool errors from one plugin within ten minutes block its tools until the server restarts.
- `plugins publisher <id> <publicKey>` binds a plugin to a publisher's Ed25519 key: it then loads only when that key signed its manifest (`plugin.xml.sig`).
- A plugin tool call now ends after two minutes, returns at most 200,000 characters, and runs at most four at a time per plugin.
- A plugin with a version number too large to read is skipped instead of stopping all plugins, and two plugins can no longer share a name.
- A plugin can call another through a shared contract. The call follows the same policy and approval rules as a tool call; a contract stays with the first provider enabled for it (`plugins bind` switches it).
- Fixed: saving the policy no longer fails with "Access to the path is denied" when another process briefly holds `policy.json` open.

## gh helper (unreleased)

- Read tools `gh_pr`, `gh_issue`, `gh_run`, `gh_workflow`, `gh_release`, `gh_repo`, `gh_label`, `gh_search`: one tool per gh group with an `action`, run at once. Arguments come from a fixed catalog; titles, bodies and logs are returned as data, not instructions.
- `git_plan` and `git_confirm` for writes, git and gh (single-use token, ten-minute life). git_confirm asks at High for a delete or a forced push. A merge pins the head commit. The repo's rules and waivers apply at git_plan and again at git_confirm. merge, pull and push refuse a tree with uncommitted tracked changes unless the sequence commits first. `reset` (`--keep` to a ref) and `delete_remote_branches` (a list, each merged into `mergedInto`, one High approval) are new git_plan actions.
- Not included: `gh api`, gist, project, cache and ruleset commands, `pr review --approve`, release assets, and any flag that reads a file, opens a browser or an editor, or picks another repo.

## Danger levels and required reason (unreleased)

- Dangerous tools have a level: Low, High or Critical (`[DangerousTool(DangerLevel.X)]`). High and Critical always ask the tray over HTTP; Low asks only for paths outside the person's folders.
- Every tool's schema has an optional `reason`. High and Critical calls must give one, or the call is refused before the tray is asked.
- A refused call names the tool, its danger level and the reason given. The tray's approval dialog shows the level, action, container and reason.

## Template options and workload gating (unreleased)

- `project_add_plan` takes `templateOptions` (name/value map), checked against `dotnet new <template> --help` for the language before `dotnet new` runs. Reserved names and dash-prefixed values are refused.
- `project_types_list` reports `available` and `missingWorkloads` per project template, from `dotnet workload list`. Workload-provided templates that the SDK does not list (such as `ios`) appear with `source` `WorkloadProvided`.
- A template whose workload is missing returns `missingWorkloads` and a `workloadToken` from the plan. `project_add_confirm` takes `workloadToken` and runs the elevated install first; a failed install writes nothing.
- A template that is neither listed nor provided by a known workload returns `needsUserChoice` and writes nothing.
- New `template_install_plan`/`template_install_confirm` for `dotnet new install` from a package id, local path or https git URL, with its own yes.

## Tray Logs page (unreleased)

- The tray writes its own log to `%ProgramData%\AiDevHelpers\logs\tray-yyyyMMdd-NNNNNN.log`. Lines are one per message, CR and LF are escaped, long lines are cut, secret-looking JSON values are masked, and the oldest files are deleted beyond ten.
- The Logs tab picks a channel (Host, MCP and Tray files found in that folder), shows its last 2000 lines, and filters them by text. It has Refresh and Open folder buttons.
- Not yet: the Host and MCP file sinks, the Windows Event Log channel, IDE log roots, live tail, regex and time-range filters, and export.

## Tray Config page (unreleased)

- The tray's Config tab lists the settings files: the global settings, the user settings (VS Code `settings.json` or Visual Studio `CurrentSettings.vssettings`), and for each open solution its repo `.aidevhelpers/config.json` and `.vsconfig` when present.
- Each file's contents are shown read-only with secret values masked. A file outside the allowed folders is shown as not read. The page refreshes when a watched folder changes and on a 30-second timer, so a newly opened solution appears.
- The tab does not write files; use the Settings tab to change toggles.
>
## IDE progress events (unreleased)

- Visual Studio sends `projectBuildBegin` and `projectBuildDone` for each project in a build (`ok` on done). They are in the default `ide_read_events` scope. VS Code does not send them yet.
- `ide_build` and `ide_run_tests` take `progressIntervalSeconds` (5 to 300, default 15), `stallSeconds` (10 to 3600, default 120) and `progressEvents` (`projectBuildBegin`, `projectBuildDone`; default both). Heartbeats are MCP progress notices when the caller asks for them.
- Heartbeats and project status are also kept per instance. `ide_read_events` returns them in `progress`, paged with `progressSinceSeq` (reply `last_progress_seq`). Bridge event paging is unchanged.
- VS Code sends `taskBegin` and `taskDone` for each task (`ok` from the exit code, null when the task has no process).
- `dotnet test` runs return `projects` (passed, failed, skipped per test project) from `ide_run_tests` and `ide_get_test_results`. The default Test Explorer mode has no per-project counts.

## Git write route (unreleased)

- `git_plan` `push` takes `pushRef`: `dst` pushes HEAD to a destination, `src:dst` pushes a source to a destination. The rules check the destination.
- New `merge` (`--no-ff --no-edit`) and `merge_abort` (only while a merge is in progress; not in a sequence). A conflicted merge lists the unmerged paths. Merging into a protected branch, or from an unknown branch, is refused.
- New `worktree_add` (new branch at a folder) and `worktree_remove` (linked worktrees only). The main worktree and the planning folder are refused.
- `delete_branch` with `mergedInto` force-deletes after an ancestor check at plan and at confirm. It stays on git.exe in the VS Code route.
- Commit, push, pull, merge and delete refuse at confirm when HEAD or the branch changed since planning. Sequences check once, before the first step.
- Git calls run with `GIT_TERMINAL_PROMPT=0` and a 5-minute no-output timeout.

## Tray watchdog (unreleased)

- The Host service keeps one tray running in each logged-on session. A tray that dies is relaunched with backoff (5 s, 15 s, 60 s, then 5 min) and the watchdog gives up after five failed starts until the next logon.
- Tray Quit tells the service, so the tray stays closed until the user's next logon. A tray the user starts by hand clears the quit.
- A tray that stops writing its heartbeat for 60 seconds is treated as hung and restarted.
- The tray no longer starts from an HKCU Run value. The installer deletes a stale one for the installing user.
- `Tray:Exe` in the Host settings overrides where the tray is found (default: beside the Host exe).
>
## Files, model server, container and WSL tools (unreleased)

- New `file_edit`: apply, insert, delete, rename and rollback text edits in a workspace root, with a byte-exact backup before every write, an atomic write and the BOM kept. Standalone path only for rename and rollback.
- New `model_server_status` and `model_server_capacity`: read the SimpleModelServer router over HTTP, loopback only.
- New `container` (logs, start, stop, restart, exec) for Docker or Podman, with JSON results and a 20,000-character output cap.
- New `wsl` (status, health, run, debug_setup) for WSL distributions. `debug_setup` writes `.vscode/launch.json` only when it does not exist.
- Toolset paths: each repo picks `VisualStudio`, `VsCode` or `Standalone` with `toolsetPath` in `.aidevhelpers/settings.json`. The server default is `IdeTools:ToolsetPath`, and `IdeTools:AllowedToolsetPaths` caps what a repo may choose. A session locks to its repo and path at its first call that finds a repo.
- On the VisualStudio and VsCode paths, `file_edit` apply, insert and delete run as the new `replaceInFile` bridge action in both IDE bridges. `container`, `wsl` and `model_server_*` run only on Standalone; on an IDE path they refuse with the path name.
- Tools that run commands (`container`, `wsl`) are marked dangerous and need the tray's yes over HTTP.

## Tray (unreleased)

- The tray reads the HTTP MCP's state (`HealthFeed`: Connected, Disconnected or PortConflict) and the `AiDevHelpers` service state (`ServiceStatus`) without needing administrator rights.
- The tray's IDE Instances tab lists the running Visual Studio and VS Code instances: IDE, repo, branch, solution or workspace path, start time and user. Rows come from the manifests the bridge already writes, after the tray checks each one (a refused manifest is traced with its reason). The open file is read from each instance's events pipe (`documentOpened`/`documentClosing`); the page's file column is not wired yet.
- The tray hosts the approval pipe (`ApprovalPipeHost`): first instance, current user only. A dangerous tool call over HTTP runs only on an exact yes; no, no tray, or a timeout refuses it. The approval dialog arrives with the tray shell.

## MCP over HTTP (unreleased)

- New `AiDevHelpers.MCP.Http` exe: the bridge's MCP tools over streamable HTTP, one process for every IDE and chat client. It binds to `127.0.0.1` on the configured port (`Http:Port`, default 5058), refuses wrong `Host` and any `Origin`, keeps stateful sessions with a 30 minute idle timeout, and reports `/healthz`. A busy port is written to `status.json` in `%ProgramData%\AiDevHelpers\mcp-http`. The stdio exe is unchanged. See `docs/mcp-http-clients.md`.
- New `AiDevHelpers.Host` Windows service that keeps the HTTP MCP running in your logon session (console or RDP), with restart backoff, health checks and a hold while servers are closing for an update. `scripts/service-install.ps1` and `scripts/service-uninstall.ps1` install and remove it; both are pinned by SHA-256 and support `-DryRun`.
- Over HTTP, tools marked `[DangerousTool]` need the user's confirmation in the tray for each call. Control and repo notices now reach every connected client instead of the last one.

## Item templates (unreleased)

- New `ide_list_item_templates` (Visual Studio only): lists the item templates Add New Item offers, with name, description, language, category and path, so `ide_add_project_item` mode fromNew has a template path to use. Filters: `filter` (name or description), `language`, `limit`.
>
## LocalizationHelper (unreleased)

- New LocalizationHelper. `string_scan` and `resx_check` moved into it from LintHelper; names, descriptions and JSON are unchanged. `lint_check` still reports duplicate resource names, now through a LintHelper reference to LocalizationHelper.
- New `localization_sync_check` and `localization_sync` (plan, then confirm with a token): compare culture resx files with the neutral one and add stubs, create a culture file or remove extra keys. The resx comment `same-in-culture` marks a value that is meant to equal the neutral text.
- New `localization_extract` (plan, then confirm with a token): moves hardcoded literals into the project's `Strings.resx` and rewrites them as `Strings.Get` or `Strings.Format`; literals it cannot rewrite safely are listed as skipped with a reason. `string_scan` findings now carry `Column` and `Interpolated`.
- New `localization_culture_check`: lists culture-sensitive calls with no culture argument, using Roslyn (`Microsoft.CodeAnalysis.CSharp` 5.12.0, new package in LocalizationHelper). Report only.
- New `localization_pseudo` (plan, then confirm with a token): writes a pseudo-localized `Strings.qps-ploc.resx` to find unlocalized text and layout limits.
- New `localization_translate` (plan, then confirm with a token): translates culture stubs through the client's model with MCP sampling, checks placeholders, and marks results `machine-translated`. It needs a client that supports sampling.

## Instance check and event filter limits (unreleased)

- `ide_list_instances` takes `solutionPath`, `expectedBranch` and `expectedWorktree`, and adds a `check`: whether the solution is open, and whether an instance is open on the expected branch and worktree.
- Instances list their git branch and worktree.
- `.claude/aidevhelpers.json` takes an `eventFilter` object (`waitSeconds`, `maxEvents`, `maxEventTextChars`, `maxSummaryMessageChars`, `maxReplyChars`). A bad value falls back to its default and is listed in `settings_warnings`.
- `ide_build` reads the router's `instance_pid`, so it no longer fails with "An error occurred".
- Replies over `maxReplyChars` are cut to fit and marked `reply_truncated`.

## Project scaffolding tools (unreleased)

- New ProjectHelper: `project_types_list`, `project_audit`, `project_fix_plan`/`project_fix_confirm`, `project_add_plan`/`project_add_confirm`, `project_add_test_plan`/`project_add_test_confirm`.
- Repo standards in `.aidevhelpers/project-standards.json`, read through repo settings and validated. The repo's own exceptions (net48 for the VS installer and bridge) are seeded.
- Every write is plan, then confirm, with a single-use token. A failed build restores the files byte for byte.
- `AiDevTools.VsCode.csproj` now sets `Nullable` and `ImplicitUsings`, as the standards require.
- Workloads: `workload_list`, `workload_check`, and `workload_install_plan`/`workload_install_confirm`. The install runs through the elevated helper with a pinned workload table (`scripts/workload-install.sha256`).
- Chat-first approvals: `elev setup tools` is refused before UAC unless `--approved-in-chat` is given. `repo-setup`, terminals, rules and allow-all-preview no longer prompt on the console; they refuse the question and say to ask in chat.
- Test project planning: with no pinned Test SDK or runner, `project_add_test_plan` asks the user in chat for the version instead of failing.

## Settings folder renamed

The repo settings folder is now `.aidevhelpers` (was `.aidevtools`). There is no fallback: move an existing repo's folder by hand
(`git mv .aidevtools .aidevhelpers`) and update its `.gitignore` line for `user.json`. Older rows below keep the old name.

## Tool backlog: done

Rows moved here from `docs/dogfood.md` once built or fixed. Each row keeps its original notes.

| # | Manual step | Today | Candidate tool |
|---|---|---|---|
| 1 | Find hardcoded user-facing literals in one folder | grep by hand, then judge each hit | `string_scan` (file or folder): list literals not in a resx, with the matching key if one exists **done** |
| 2 | Check resx keys for duplicates | Only found at build (MSB3568) | `resx_check`: duplicate names, unused keys, missing keys **done** |
| 3 | Find MSBuild and the VS install | vswhere by hand, passes `-MSBuildPath` | `build_env`: VS install, MSBuild path, VSSDK targets present **done** |
| 4 | Read a failed CI step | `gh run view --log-failed` and grep | `ci_failure` (PR number): failing job, first error lines **done** |
| 5 | Check PR checks while waiting | `gh pr checks --watch` | `pr_checks` (PR number): status per job, no watch loop **done** |
| 6 | Pick tests for a change | Not used; ran full runs | `test_affected` (exposed in MCP Core, not loaded in this session) **done** |
| 7 | Git status and commit/push | Bash `git` | `git_status` and `git_plan`/`git_confirm` (in MCP Core, not loaded in this session) **done** |
| 8 | Read failed tests after a Test Explorer run | `ide_search_output` on the `Tests` pane for `[FAIL]`, since `ide_get_test_summary` gives counts only and `ide_get_test_results` finds no TRX | `ide_get_test_summary` returns failing names and messages **done** |
| 9 | Launch a second VS on a scratch `.sln` for the live mutation checks | `ide_launch_instance` waited 120 s and reported no bridge; no new `devenv` started and the open instance kept its solution | `ide_launch_instance` that starts a new instance (or says why it cannot), so `docs/self_test.md` can run its mutation checks. Fixed: `/edit` removed, a new instance starts. |
| 10 | Run Code Cleanup on a document | `ide_code_cleanup` returned `E_FAIL`: the command `Edit.RunCodeCleanup` does not exist in VS 18.0 | `ide_code_cleanup` that runs the default profile. Fixed and checked live: runs `EditorContextMenus.FileHealthIndicator.RunDefaultCodeCleanup`. |
| 13 | Run the VideoForensics debug script elevated | `run_elevated_script` refused: `elev.exe` not found next to the MCP server (`src/MCP/Server/src/bin/Release/net10.0-windows`). Fell back to `sudo` from `run_in_terminal`. | `run_elevated_script` that works from a fresh build, or a build step that copies `elev.exe`. **Fixed**: checked live, `run_elevated_script` ran `scripts/elevated-check.ps1` and returned exit 0, `elevated: True`; `elev.exe` is now next to the server. |
| 14 | Open Visual Studio elevated so a script can attach to a LocalSystem service | `ide_launch_instance` starts a non-elevated instance; the elevated script's DTE lookup then finds no Visual Studio. | `ide_launch_instance` with `elevated: true` (UAC prompt), like `terminal_session` `elevated: true`. Built differently (repo-setup plan, unit 14): the launch is elevated by a repo/user policy (`elevation.json`, `user.json` mode) with `relaunchElevated` for a running instance, not by a tool argument. Checked live (row 18): launch elevated works. |
| 15 | Restore NuGet packages before a build or `package_outdated` | No aidevtools tool restores; ran `dotnet restore`/`dotnet build` in the shell and passed `--no-restore` to `dotnet format`. `package_outdated` even says "Restore first". | `package_restore` in PackageHelper: `dotnet restore` for the solution, returning ok, exit code and the output tail. **done** (`package_restore`, aa82367; not yet run through a rebuilt server) |
| 18 | Check an elevated Visual Studio launch from repo policy | Run live on a scratch repo (`elev repo-setup`, then `ide_launch_instance`): the project was listed, the launch returned `elevated: true`, the bridge answered `ide_bridge_health` (pid 19680), a second launch reused it (`already_running: true`, `elevated: true`), and `ide_start_debugging` ran in it. A direct token query from this non-elevated shell returned `TokenElevation=1`: the token of an elevated same-user process is readable, so `ProcessElevation.Of` reads it as elevated through the normal path, not through the access-denied branch its comment assumed. Not run: opening the same solution non-elevated and expecting `ide_start_debugging` to refuse (covered by `DebugElevationGuard` tests only; the repo mode was set to `always`, so a non-elevated instance needed a mode change). | Comment corrected in `ProcessElevation.cs` (the normal path is the one the live check used; the access-denied branch is a fallback). 3 tests pass. Refusal check done live: repo mode set to `always` (via `elev repo-apply`), then `ide_start_debugging` on the non-elevated wip instance (pid 38304) returned the refusal ("needs administrator rights ... not elevated"). Relaunch elevated not run (it would save and close that instance). **done** |
| 20 | Run an elevated script in a visible window | Built and run live (`elev run --visible`): the window opens elevated, the transcript comes back, a failing script holds the window until Enter. The first live run found that named parameters did not bind (the wrapper splatted an array); fixed by running the script as a child `pwsh -File` and covered by a test that runs the real wrapper. The rerun after reinstalling the broker with `-ExitCode 3` returned the transcript with the script's output and `elevated: True` (the exit code was not shown in the paste). | Nothing open. |
| 19 | Install a missing interpreter | `tool_install` `plan` for node checked live: it returned the exact `winget install --id OpenJS.NodeJS.LTS --exact --source winget` command, a token and `needsAdmin: true`, and installed nothing. Not run: `confirm` (node is already installed here) and `setup tools` (this console is not elevated and `%ProgramData%\AiDevHelpers\script-helper\tools` does not exist, so the elevated installer script was never approved). `plan` offers an install even when the tool is already on PATH. | `tool_install` `plan` should say the tool is already installed. Run `scripthelper-setup.exe tools` elevated, then confirm on a machine missing a tool. **Built in code** (`tool_install` plan returns "already installed" with no token when the program is on PATH; not yet checked live) **Checked live**: `tool_install` plan for node says it is already installed, with no token. |
| 21 | Allow all for a repo without the manual console dance | Turning on allow-all for this repo took four steps across files and consoles: add `"allowAll": true` to `.aidevtools/settings.json`, find `scripthelper-setup.exe` (not on PATH), `register` (refused on a ReFS Dev Drive until the check was widened), then `allow-all` with two confirmations. Any edit to `settings.json` revokes it. | Simplify: one command that creates the settings request, registers the repo and runs the allow-all confirmations (`elev repo-setup` could offer it); put the setup exe on PATH or give `elev` a `setup` verb that starts it elevated; keep the double confirmation and the console-only answers. Partly built (single-helper-exe plan): `elev run` now registers the repo, starts the broker and asks to add a script to the user's allows by itself, without editing the repo; allow-all itself is unchanged. Run end to end on this machine: `scripts/install-script-helper.ps1`, then `elev run F:\source\McpBridge scripts/elevated-check.ps1` printed `elevated: True` with allow-all active. On a scratch repo with no allowlist and no allow-all, `elev run` then did the register prompt, the "add it to your allowed scripts" prompt and the allow approval live, with no errors. The manifest approval of a listed script was also run on a scratch repo: register, then the approval prompt showing project, script, pinned files, fingerprint and allowlist hash, then the script ran (output seen). **Checked live**: the two confirmations were asked in chat, then `elev allow-all-apply` (one UAC prompt, no console questions) wrote the allow for the scratch repo. `elev allow-all-preview` shows the hash read only. The allow is signed under ProgramData and listed in the repo user.json. ScriptHelper 478/478 pass. **Checked live**: allow-all approved for a scratch repo with chat confirmations and one UAC prompt. |
| 22 | Run tests in a freshly launched VS instance | `ide_run_tests` returned ok on a just-launched instance (pid from `ide_launch_instance`), but `ide_get_test_results` and `ide_get_test_summary` kept saying "No finished test run" for over 2 minutes and the Tests pane showed only the startup lines; `ide_open_solution` also started a second instance for the same solution. Ran `dotnet test` instead. | Have `ide_run_tests` wait for the discovery and the run to finish (or report "not started"), and make `ide_open_solution` reuse a running instance. **Built in code** (`ide_get_test_summary` and `ide_get_test_results` say the run is still running instead of "No finished test run"; `ide_run_tests` still returns at once and does not wait; not yet checked live) **Checked live**: a run started on McpBridge; the result call said it was still running, then reported 1377 of 1377 passed. |
| 12 | Stop a hung test host that holds the test outputs | `ide_kill_process` refuses a PID the bridge did not start; the shell `Stop-Process` needed the user's yes | A tool that lists test hosts left by a finished run and stops them by PID with the user's confirmation **Built in code** (`test_hosts_list` returns a token; `test_hosts_stop` kills only those pids with the start time recorded; tests 264/264; not yet run live) **Checked live**: `test_hosts_list` found a stand-in testhost; `test_hosts_stop` killed it with the token after the user said yes. |
| 11 | Run all tests after a build | `ide_run_tests` returned `E_FAIL` repeatedly after the first Test Explorer run of the session (even after waiting); fell back to `dotnet test` in the shell | `ide_run_tests` that reports why Test Explorer refused (busy, stale run, discovery) and retries once, or cancels a stuck run. **Fixed in code** (Vs2026 IdeActions: retries once after 3 s, then reports the HRESULT and what to do; not yet checked live) **Checked live**: a second `ide_run_tests` during a run was refused on both attempts and returned the HRESULT and advice instead of a bare E_FAIL. |
| 27 | Format all code | Ran `dotnet format` in the shell; the user wanted formatting through VS. | `ide_format_document` over every file in the solution, or a solution-wide format in the IDE. **Checked live** on a scratch solution: `formatSolution` formatted and saved every .cs file under the solution folder, and touched nothing outside it. |
| 17 | Test a few projects while a whole-solution Test Explorer run is going | `ide_run_tests` runs every test project, takes minutes, stops the bridge answering, and its testhosts lock the Debug output so `dotnet build` of the same projects fails; ran `dotnet test <project> -c Release` in the shell | `ide_run_tests` with a project or filter argument, and a result call that says "still running" instead of "could not read the pane" **Checked live**: `ide_run_tests` with `project` ran `dotnet test` on only that project in a scratch solution. |
| 24 | Stage, commit and push one change | `git_plan` then `git_confirm` per action: six calls for one commit (stage, commit, push), 126 plan calls in one session | `git_plan` with a `sequence` (stage, commit, push) that returns one token and runs them in order, stopping at the first failure. **done** (`git_plan` `sequence` in SourceControlService; each step is rule-checked at plan and confirm; 4 tests added, helper suite 45/45 passing; MCP Core builds; not yet run live through a rebuilt server) **Partly live**: a sequence of stage and commit with `action` set to an empty string returned one token and `git_confirm` ran both steps in a scratch repo. Omitting `action` still fails with "Give either action or sequence"; cause not found. **Checked live**: a sequence with no `action` returned one token; `git_confirm` ran stage and stopped at the commit, which had nothing to commit. |
| 28 | Build with warnings as errors | `dotnet build -warnaserror` in the shell: 43 errors, mostly CS1591 missing XML comments in Bridge, plus VSSDK MSB4018 (System.Security.Permissions not found) and output locks. | `gate_run` reports notices, warnings and errors per project from the IDE error list; the VSSDK failure is listed as a known environment issue. **Checked live** on a scratch solution with a warning-as-error: the gate printed the per-project counts. The count is doubled (each error is listed twice in the output); not fixed yet. |
| 16 | Build and test while the solution's VS instance is busy | `ide_build` returned "The IDE instance did not accept the connection in time" for the registered McpBridge instance for several minutes, even after waiting; fell back to `dotnet` in the shell | `ide_build`/`ide_run_tests` that report the instance as busy or hung and offer to relaunch it, instead of only a timeout. **Fixed** (IdeInstanceRouter: a timeout now returns `busy: true` and a hint to check `ide_bridge_health` and relaunch with the user's agreement; Bridge tests 34/34 pass; not yet run live) **Built in code** (busy flag and relaunch hint; a running-but-silent instance is no longer reported as a plain timeout) **Checked live**: with the VS process suspended, `ide_build` returned `busy: true` with the hint. |
| 25 | Unlock build output held by the aidevtools server | `taskkill` on `AiDevHelpers.MCP` PID 20064 (MSB3026 lock). That dropped the aidevtools connection for the rest of the session. | The build step closes its own server locks, or the server reconnects without losing the session. **Checked live**: `gate-build` stopped the repo MCP server by pid and printed the reconnect note; the build ran. |
| 26 | Close Visual Studio before the extension reinstall | `taskkill` without `/F` closed devenv PIDs 38304 and 25372 without saving. Unsaved edits may have been lost; not known. | `ide_kill_instance` (saves first, refuses if anything is unsaved) or a graceful close that reports unsaved documents. **Checked live**: with VS open, the reinstall refused, named the pid and said not to use taskkill. |
