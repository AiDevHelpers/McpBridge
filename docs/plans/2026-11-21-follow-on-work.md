# Follow-on work, 2026-11-21

Status (2026-12-06, audited against wip): IN_PROGRESS. Phases 1, 3, 5, 7 done; 2 and 4 need live IDE checks; 6 needs end-to-end lite and full gate; 8 and the server restart item to re-verify. Builds on the archived [helpers follow-up plan](archived/2026-11-20-helpers-followup.md), which is done.

## Decisions

- D1 Source control helper uses the IDE source control APIs. Feasibility is spiked first (Phase 2), because Visual Studio may not offer pull, push and stash. A fallback to the git CLI is decided after the spike.
- D2 Output helper writes to the Visual Studio Output window and the VS Code Output panel, chosen per call. The per-repo choice is stored in the shared repo config (D5).
- D3 Package helper checks NuGet (`nuget.config`, `Directory.Packages.props`, xunit analyzers, Microsoft.CodeAnalysis.NetAnalyzers), pip (`requirements.txt` or `pyproject.toml`) and npm (`package.json` and its lockfile).
- D4 Lint helper aligns `.editorconfig`, `dotnet format` and analyzer severities, and checks ESLint for TypeScript and JavaScript. TSLint is reported as deprecated, with ESLint recommended. Detection: `tslint.json` or a `tslint` dependency.
- D5 One per-repo config file, `.claude/aidevhelpers.json`, holds the output channel locations and the preferred IDE. Both items read and write it.
- D6 The full gate is the `full-gate` skill: the repo's `.claude/reference/full-gate.md` if it exists, otherwise stack detection (dotnet, npm, pip, go, cargo). The gate helper runs the same steps. The package helper's gate step and the gate helper are one thing, owned by Phase 6.
- D7 Write actions (commit, push, stage, branch, stash) need the two-step approval used for extension Add (D13). A commit never adds the Claude attribution lines.

## Answered open questions

- Q1 Gate definitions: answered from the `full-gate` skill (D6). The lite gate definition was not found in the skills; check `.claude/reference/` before Phase 6.
- Q2 Preferred IDE: tie-break only. The preference applies only when the ambiguity error would fire. Otherwise the call still needs `ide` or `instancePid`.
- Q3 Localization: `.resx` for the .NET helpers and a JSON table for the TypeScript side. English only for now; other languages can be added later.
- Q4 Self tests: each helper's self-test markdown is embedded as a resource in its library, and the bridge reads it at runtime. A "full" self test runs every MCP tool of the helper once against a fixture and checks the reply shape.

## Open questions (block the named phase)

- Q2 Preferred IDE: does a stored preference override the ambiguity error (ide-bridge.md routing), or only break a tie? Blocks Phase 3.
- Q3 Localization mechanism: `.resx` for the .NET helpers and a JSON table for the TypeScript side, or one approach? Which languages? Blocks Phase 7.
- Q4 Self-test docs: is each helper's self-test markdown embedded as a resource in its library, and how does the bridge read it? What counts as a "full" self test? Blocks Phase 5.

## Phases (each ends with a review gate)

### Phase 1: Lint helper (D4, D7 not needed)
- Status: done. LintHelper (11 unit tests pass), `lint_check` MCP tool. Live run on this repo reported: no root `.editorconfig`; ESLint flat config missing in `Installers/VsCode/Core` and `Installers/VsCode/Installer`; `dotnet format --verify-no-changes` fails (exit 2) on the VS Installer code (VSTHRD010 warnings). Follow-up (review): the repo now has a root `.editorconfig` and ESLint flat configs with `npm run lint` in both TypeScript projects (also run in CI and the project build), and `lint_check` on this repo reports no findings. `dotnet format --verify-no-changes` still fails on the VS Installer code (VSTHRD010) and is not part of the gate.
- Acceptance: a repo with mismatched `.editorconfig`, `dotnet format` and ESLint settings reports each mismatch, and fixing them makes the check pass. TSLint is reported as deprecated.
- Gate: the helper's unit tests, plus the lint check on this repo.

### Phase 2: Source control spike, then helper (D1, D7)
- Status: helper built (`SourceControlHelper`: status, diff, planned writes with single-use tokens; 13 tests pass against a scratch git repo). MCP tools `git_status`, `git_diff`, `git_plan`, `git_confirm`. Deviation from D1: Visual Studio and VS Code both use `git.exe` for now. The VS Code git API path is not built; it needs bridge actions and is deferred to a later unit. Live checks in each IDE are not run.
- Spike: confirm which of status, diff, stage, commit, pull, push, branch, switch and stash each IDE's API supports. Record the result in the plan.
- Spike result (2026-11-21):
  - VS Code (`vscode.git` `Repository` API, microsoft/vscode `extensions/git/src/api/git.d.ts`): status, diff, add (stage), commit, pull, push, fetch, createBranch, deleteBranch, checkout (switch), createStash, applyStash, popStash, dropStash all exist. No separate `stage` or `switch` method: staging is `add`, switching is `checkout`. Full coverage.
  - Visual Studio: no public Git operation API found. Team Explorer's Git assemblies (`Microsoft.TeamFoundation.Git.CoreServices`, `.Provider`) expose internal types only (IActiveGitFile, ICollaborationSession). The VS extensibility docs landing page names no Git API. Not a full search of learn.microsoft.com, so not a proof of absence.
  - Sonnet research (2026-11-21, read-only): no public VS Git operation API. Team Explorer's `Microsoft.VisualStudio.TeamFoundation.Git.Extensibility` exposes read-only info only: repo path, current branch, remotes, branch name and SHA. Status (pending changes), stage, commit, pull, push, fetch, branch, switch and stash are internal (`IGitRepository` in `Microsoft.TeamFoundation.Git.Contracts.dll`), not an SDK. No public NuGet package has the write operations.
  - Recommendation (D1 fallback): for Visual Studio, use `IGitRepositoryInfo` for the repo path and branch, and run `git.exe` for every operation. Use the VS Code API for VS Code. Awaiting approval.
- Acceptance (after the spike): each supported operation returns a structured result, and each write needs two-step approval.
- Gate: tests against a scratch repo, and a live check in each IDE.

### Phase 3: Preferred IDE and the repo config (D5, Q2)
- Status: done. `RepoConfig` reads and writes `.claude/aidevhelpers.json` (keeps other keys; a malformed file throws instead of being overwritten). Routing uses the preference only when the ambiguity error would fire. `ide_set_preferred` and `ide_get_preferred` tools. 14 bridge tests pass, including the precedence cases. Red run not recorded: the code was written before the tests.
- Acceptance: a stored preference answers tool calls without asking, and a call with an explicit `ide` still wins.
- Gate: tests for the config read and write, and for the precedence rule.

### Phase 4: Output helper (D2, D5)
- Status: write path built. `OutputHelper` (per-repo channel IDE in `.claude/aidevhelpers.json` under `outputChannels`; 6 tests pass). MCP tools `output_channel_set`, `output_write` (tool names are `OutputChannelSet` / `OutputWrite`). Bridge action `outputWrite` in VS Code (named `createOutputChannel`, extension tests pass) and Visual Studio (`IVsOutputWindow` pane named by a GUID derived from the channel name; VS Core builds). Reading back is not offered. Live checks in both IDEs are not run; protocol doc and fixtures are Phase 8.
- New bridge actions for creating and opening a named channel. Needs fixtures and protocol doc entries (Phase 8).
- VS Code cannot read other channels (ide-bridge.md Limits). Creating and writing is supported, reading back is not.
- Acceptance: the log helper writes to a channel, and the channel location persists per repo.
- Gate: live check in both IDEs.

### Phase 5: Self tests (Q4)
- Status: done. Each helper's `SelfTest.md` is an embedded resource (`AiDevHelpers.SelfTest.md`). MCP tools `self_test_list` (helper versions and the Core version) and `self_test_read`. Coverage tests (3 pass): every helper embeds a self-test, and every MCP tool of each helper is named in its self-test. Full self tests are written as steps; they are not run automatically. Live steps are marked NOT RUN where they need an IDE.
- Acceptance: each helper has an embedded self-test markdown, and the bridge reports its version from the Core DLL. Criteria for "full" come from Q4.
- Gate: a test that each helper's markdown is present.

### Phase 6: Package helper and gate helper (D3, D6)
- Review follow-up: `AffectedTests` in TestingHelper and the `test_affected` tool (7 tests) cover "run only the affected tests". This repo now has `.claude/reference/full-gate.md` (MSBuild build through `scripts/gate-build.ps1`, solution tests, and the npm lint, build and test steps for both TypeScript projects). The gate build was run: its only errors are file locks from running `AiDevHelpers.MCP` processes, so the full gate has not passed end to end. The lite gate is still undefined.
- Status: partly done (see the follow-up above). `PackageHelper` (NuGet, pip, npm checks; 7 tests pass) and `GateHelper` (steps from `.claude/reference/full-gate.md` or detected from the stack, runs stop at the first failure; 7 tests pass). MCP tools `package_check`, `gate_plan`, `gate_run`. Not done: the test helper change to run only affected tests, and the lite gate (its definition is still not found). This repo has no `.claude/reference/full-gate.md`, and its root has no `package.json`, so the gate detects only the solution; the two VS Code TypeScript projects are not in it until a reference file names them.
- Package: check the configs and packages in D3, then run the full gate's build step.
- Gate: run the full gate (D6) on this repo. Lite gate once its definition is found.
- Extend the test helper to run only the affected tests.
- Gate: unit tests, plus a full-gate run on this repo.

### Phase 7: Localization (Q3)
- Review follow-up: the MCP Core tool replies are moved too (60 sites, `src/MCP/Core/src/Resources/Strings.resx`), and `HardCodedStringTests` now scans MCP Core. Five user-facing strings in another session's uncommitted `IdeTools.cs` and `TestSummaryParser.cs` are listed as PENDING in the allowlist, to move when that work is committed. The Visual Studio C# bridge (net48) is still not covered.
- Status: done for the helpers and the VS Code extension. Each helper has `Resources/Strings.resx` and `Strings.cs` (about 140 messages moved, English only). `HardCodedStringTests` fails on any multi-word literal in a helper that is not in `hardcoded-strings-allowlist.txt`, and checks every `Strings` key exists. The extension uses `strings.en.json` and `t()` (16 messages), with tests. All helper suites, Core (132) and the extension tests pass. Not run: the extension inside VS Code (the JSON import needs Node 22 or later in its extension host), and TerminalControl's window tests.
- Last, because it touches every helper's strings and would conflict with the phases above.
- Acceptance: no user-facing string is hard-coded in a helper. The languages are those from Q3.
- Gate: a test that fails on a hard-coded string, plus the existing suites.

### Phase 8: Docs, solution and fixtures
- Status: done. `docs/ide-bridge.md`, `conformance/protocol.md` and the README list every new tool and action (`outputWrite`, the preferred-IDE routing tie-break, the helper tools, and the previously undocumented `status`, `listOutputPanes`, `listDebugSessions`, `getDebugOutput`, `prepareKill`). New fixture `output_write_refused_by_generic_bridge`. CI packs the five new helpers on a tag. `DocsMatchCodeTests` (red run recorded first) fails when a tool or action is missing from the docs, a project is missing from the solution, or a packable helper is missing from the Pack step. Locally it also flags `ide_get_test_summary`, which is in uncommitted work from another session and not in the committed code.
- Update `AiDevHelpers.slnx`, `conformance/protocol.md`, `docs/ide-bridge.md` and the README for each new tool and action.
- Add conformance fixtures for each new bridge action.
- Give each new helper's library a NuGet package (per-helper versioning, as in D19) and add it to the CI pack list.
- Gate: the tool count matches the new total, and the protocol doc and fixtures match the code.

## Todo

- Done: restart signal for aidevtools (pause, close, update, reopen, resume). Each chat has its own server process, so the state is a file every server reads: `%ProgramData%\AiDevHelpers\control\state.json` (`running`, `paused`, `closing`). A call-tool filter refuses tool calls while not running (the two `server_control_*` tools always work), and a background service pushes a log notification (`AiDevHelpers.Control`) to its chat on each change and stops the process after `closing`. `scripts/update-aidevtools.ps1` runs pause, close, update, resume and always resumes at the end. Reopening is the chat reconnecting (Claude Code: `/mcp reconnect`). Checked end to end against a real server process with a private ProgramData (pause refuses, notifications arrive, resume works, closing exits) and by 11 unit tests. Not checked: how Claude Code shows the notification, and the script's update step against the real servers.

- Open: the shim's tokens are on disk as DPAPI-protected files, so any program running as the same Windows user can decrypt them. If the machine has a TPM, keep the tokens in the TPM (or memory only) instead. Check for a TPM at startup and fall back to DPAPI without one. Needs a design decision first.

## Carried-over items

Fix:
- The Insiders `test.hotReload` is blank (owner: the user sets the option; the reply is `null` until then).
- Done in review: the flaky `StopClosesThePipe_AndStartReopensIt` test now waits for the pipe to close and retries the reconnect instead of sleeping (3 runs pass).
- Done in review: the silent-instance timeout test is not skipped in CI; the CI Test step runs all Bridge tests, so it already runs there.

Accepted (not work):
- D15: coverage lives in `TestingTools`.
- D28: Visual Studio extension listing is not built.
- D30: Visual Studio coverage uses the `dotnet-coverage` CLI.
- Bookmarks: only open documents are visible, and names aren't stored.
- Only `main` and `dev` require checks. `wip` is the working branch.

Verify on a real install:
- The `.vsconfig` key `aidevhelpersErrors`.
- Whether Claude Code displays MCP log notifications.

Decide:
- The `2005` error for a multi-ID VSIX install: accepted. You directed that the VS Installer dialog installs one VSIX into both Community and Insiders, and the docs say so.
- The VS Code bridge stall after stacked-window restarts (investigate or accept).

## Verification gate

- Each phase's gate passes, and the stdio server lists the new tools.
- Each item that touches a running IDE is live-checked.
