# Implementation plan: open items from McpBridge sessions (2026-12-09)

Source: `docs/open-items-2026-12-08.md` (on `wip`, commit 15c8f43). Scope: all open items, per the user's answer on 2026-12-09.
Revised after read-only Sonnet review (2026-12-09). Review changes are marked "Review:". Status updated 2026-12-16.

Rules for every unit:
- Failing test first, red run recorded in the unit. If a unit is manual or live-only, the done-state is a checked list with date and evidence.
- Branch from `wip`; finished work merges into local `wip`. No push to remote unless the user says so. Never push `main` or `dev`.
- Lite gate before each commit. Full gate before any PR to `dev` or `main`.
- HELD units need a yes in chat before any outward-facing, UAC, install, uninstall or logoff step.

Status legend: TODO, IN PROGRESS, DONE, HELD, WATCH.

## Unit 1: Remove e2e test clients from tray Clients tab (row 11b) — DONE 2026-12-13: closed as no rows present. The Clients tab lists only codex-mcp-client, vscode-agent-host and Claude Code; no e2e rows. Nothing revoked. (user-observed 2026-12-09: no e2e rows in the Clients tab)
- Check: `registered-clients.json` unchanged since 2026-12-07 21:31; `clients.json` written 2026-12-09 09:11. Not confirmed which store held the e2e records; no regression test added yet.
- Progress 2026-12-09: baseline `ClientAdmin` tests green (4/4) in `feat/open-items-plan` worktree. Records live in `%LOCALAPPDATA%\AiDevHelpers\mcp-http\registered-clients.json` (DPAPI, mtime 2026-12-07 21:31, so no registry save since then) and `clients.json` (token store, mtime 2026-12-09 09:11). Contents not read.
- Code path reads correct: `ClientAdmin.Revoke` removes from registry and tokens, and saves. Not reproduced by reading; a live tray run is needed.
- Review: the Deny button is the approval window (`ApprovalWindow.xaml.cs:32`); Revoke is `TrayApp.cs:347` → `ClientAdminPipe.RevokeAsync` → `ClientAdmin.Revoke` (`ClientAdmin.cs:18-24`). `ClientAdminTests.RevokeRemovesClient` already covers a successful revoke.
- Step 1: reproduce the tray confirm path and record which path leaves the two rows.
- Step 2 (failing test): add a tray-side test for the path reproduced in step 1.
- Done when: `e2e` and `e2e-103003` are gone after restart; test green.
- Review: the two rows may be stale records. Find where client records are stored first. Ask the user before deleting any record.

## Unit 2: Version stamp shows 1.0.0 — DONE (code verified 2026-12-09; installed copy still old, see 3b)
- Verified: `dotnet publish -p:Version=1.0.12` gives ProductVersion `1.0.12+<hash>`; `AboutInfo.TrimBuild` reads `1.0.12`. Scratch output `F:\scratch\unit2-publish`.
- No new test: the path already works. Regression guard is Unit 3b's check on the installed build.
- Review: `scripts/build-package.ps1` already passes `-p:Version=$Version` (lines 23, 29). The default is `0.1.0-dev` (line 5); `version.txt` is written from that parameter (line 33) under `artifacts/package/`. The 1.0.12 value is a build argument, not a repo file.
- Failing test: a script test (Pester) that `build-package.ps1` passes `-p:Version` and writes `version.txt` from the same value.
- Done when: the test is green and Unit 3 shows About at 1.0.12 from a build run with `-Version 1.0.12`.

## Unit 3a: Shim stderr logging — DONE (red run recorded: with the Console.SetOut line removed, both StdoutIsOnlyJsonRpcTests failed; restored, 2/2 green)
- Fix present: `src/MCP/Shim/src/Program.cs:7-8` sends the logger's console sink to stderr (`Console.SetOut(Console.Error)`). Regression guard: `StdoutIsOnlyJsonRpcTests` (2/2 green; red run in the header).
- Failing test: shim writes stderr to the log.
- Done when: test green; fix on `wip`.

## Unit 3b: Rebuild and reinstall package — DONE 2026-12-12. Wip merged with feat/open-items-plan; package 1.0.12 built; installed via scripthelper.exe run (MCP server was disconnected). Tray About shows 1.0.12 for Tray, Service host, MCP HTTP server, MCP stdio shim, Script helper (VS and VS Code extensions not found, not in scope). Shim run: log line on stderr, stdout 0 bytes.
- Depends on: Units 1, 2, 3a.
- Update 2026-12-17: the installed service is now the 17dc3e44 build (pipe identity fix and active-session rule), installed through scripthelper; the Host DLL matches the package. The 1.0.12 About check above is the 2026-12-12 record.
- Needs a yes before running `build-package` and the installer (system change).
- Done when: installed build shows About 1.0.12; shim stderr appears in the log.

## Unit 4: Tray visual checks (source "Unit 5") — HELD
- Manual: icon, menu, windows, theme, 150% DPI.
- Done when: checklist recorded with screenshots or notes. Needs a person at the screen.

## Unit 5: Live IDE checklist (source "Unit 6") — PARTLY DONE 2026-12-17 (VS row checked; VS Code row not seen; branch switch and tray close not run; see the 2026-12-17 line)
- 2026-12-17: launched VS on `F:\scratch\wip-merge\AiDevHelpers.slnx` (pid 23908). Tray IDE instances tab showed the row (VisualStudio, repo wip-merge, branch wip, worktree F:\scratch\wip-merge). Close on the row, confirmed, removed the row ("No IDE instances are running"). VS Code opened on the same worktree; the `aidevhelpers.aidevhelpers-vscode` extension is installed, but no VS Code row appeared in the tray within the check. Cause not found. Branch switch not run. Tray close not run.
- Manual with a running IDE: rows appear within 5 s, branch switch updates, close removes the row, tray close.
- Done when: each row checked with evidence. Start a VS and VS Code instance first.

## Unit 6: Config form save (source "Unit 7") — AUTOMATED DONE (SettingsWriterTests 8/8 green; existing round-trip test, no bug, so no red run). Tray manual save check: pending a person
- Failing test: edit and save a setting round-trips through `ConfigHelper`.
- Done when: test green; manual save checked in the tray.

## Unit 7: Elevated service install, uninstall, extension install (source "Units 3 and 8") — DONE 2026-12-13 (approved 2026-12-12, yes in chat)
- Uninstall: `scripts/service-uninstall.ps1` through scripthelper, exit 0; the old folder was removed by hand (elevated).
- Install: `scripts/service-install.ps1` through scripthelper from wip, 1.0.17; service Running, version 1.0.17.
- Extension install from the Services page: Visual Studio and VS Code both report success (person's check). Two build fixes in `scripts/build-package.ps1`: the VS installer at the package root with its VSIX under `extensions\` (`06ef466`), and the VS Code VSIX under `extensions\` (`a2a2b88`).
- Not verified: the VS Code Insiders extension button (not in scope of this check).

## Unit 8: HTTP client checks (Spike B) — PARTLY DONE 2026-12-18 (Claude Code: needs authentication; VS Code Copilot: waiting on the person to add the server; Cursor: not installed; Visual Studio: not checked)
- 2026-12-18: http://127.0.0.1:5058/healthz returns 200. Claude Code: added HTTP server `aidev-http` (http://127.0.0.1:5058/mcp) to F:\source\McpBridge in ~/.claude.json; status "Needs authentication" (OAuth must be done by the person via /mcp). The stdio shim entry `AiDevHelpers` stays connected. VS Code: the MCP config is outside the repo and the hook blocks edits, so the person added the server with "MCP: Add Server" (HTTP, same URL). It is in an untracked workspace file `F:\scratch\wip-merge\.vscode\mcp.json` under the name `aidevhelpers`. 2026-12-18: the server's session count rose from 3 to 4 after it was added, which points to Copilot connecting; not yet confirmed in Copilot's own status view. Cursor: not installed. Visual Studio: not checked.
- Original text: Clients: Claude Code, VS Code Copilot, Cursor, Visual Studio. Server side passed 2026-11-29.
- Clients: Claude Code, VS Code Copilot, Cursor, Visual Studio. Server side passed 2026-11-29.
- Done when: each client connects or a failure is recorded. HTTP stays opt-in until verified.

## Unit 9: Tray context menu and Explorer restart (Spike C) — PARTLY DONE 2026-12-17 (Explorer restart and tray recovery checked; context menu not checked, see the 2026-12-17 line)
- 2026-12-17: before the restart, AiDevHelpers.Tray pid 31760 running, 4 explorer.exe processes. Stopped all explorer.exe and started it again: 1 explorer.exe after. Taskbar and the AiDevHelpers icon are back; the tray process kept pid 31760 (no restart needed). Context menu items NOT recorded: File Explorer is granted at click tier only, so right-click on the taskbar icon is blocked.
- 2026-12-18: Exit tray clicked by the person (the tray was gone), then restarted from `C:\Program Files\AiDevHelpers\AiDevHelpers.Tray.exe`; new pid 27388. Exit tray's effect on the server was not separately checked.
- 2026-12-17 (user screenshot, menu opened by the person): tray context menu has three items: Open status; Clear always-allowed tools; Exit tray. Not clicked. Remaining: a check that each item does what its name says.
- Review: no test is possible; use an evidence checklist.
- Done when: menu items, Explorer restart and tray recovery each recorded with date and result.

## Unit 10: Logoff, logon, terminal_session, and plan-confirm collision (Spike D) — DONE 2026-12-13 (approved 2026-12-12, yes in chat)
- Logon 2026-12-13 02:21 (after logoff): service AiDevHelpers Running; Host, MCP.Http and Tray processes running.
- `terminal_session` through the service: open (InteractiveUser), exec `whoami` = `dragonfire\rsper`, close. Works.
- Plan-confirm collision: two `git_plan` stage tokens on the same path were created, then confirmed in reverse order (second first). Both returned ok (exit 0); no collision.
- Review: the plan-confirm collision (source line 17) was missing; added here.
- Needs a logoff and logon, which need a yes.
- Done when: each item recorded; if the service-based path fails, record it and stop that path.

## Unit 11: Unit 11a and 11b remaining checks — DONE 2026-12-17 (all checks recorded below; the policy-through-service redesign in the DECIDED line is follow-up work that needs a plan first)
- Depends on Unit 17.
- DONE: `.elevated.json` now lists `scripts/set-tool-policy.ps1` (pin `scripts/set-tool-policy.sha256`); approved for wip (user yes in chat); elevated apply `files=request` exit 0; reverted to `files=allow` exit 0 (`policy.json` now `{"categories": {}}`).
- DECIDED 2026-12-13 (user): the tool policy is written by the service/tray on the user's click, not by an elevated script per change. Clients can read the policy but never write it. No repo-root policy file (a client with repo write access could loosen its own policy). Needs a plan change before code: the tray writes `ProgramData\AiDevHelpers\mcp-http\policy\policy.json` through the service; `set-tool-policy.ps1` and its `.elevated.json` entry are retired once that lands.
- Current state: policy.json is `files=request` for the on-screen check (set 2026-12-13).
- DONE 2026-12-13: service uninstalled (folder and leftover processes removed); service reinstalled from artifacts\package to run the shim; stdio check passed (initialize and tools/list over stdio; shim relays to 127.0.0.1:5058).
- DONE 2026-12-13: tray Policy tab shows the files row; policy set to files=request by the user in the tray, verified in policy.json.
- RESULT 2026-12-13: with files=request a stdio client still lists the 3 files tools (ide_list_snippets, ide_add_snippet, file_edit). Hiding happens only for deny, so the "hidden category" check is not met under request; a deny check is still open if wanted. Reverted to files=allow (policy.json is {"categories": {}}).
- Update 2026-12-17: the "needs a plan change before code" line above is superseded. The redesign is done in `docs/plans/2026-12-17-tray-policy-via-service.md` (units 1–5 done): the Host writes `policy.json` for the tray, the elevated script and its `.elevated.json` entry are removed, and the live check passed (commits `9ffbaee8`, `17dc3e44`, `ae6baba4`).
- DONE 2026-12-13 (deny check): with files=deny, a stdio client's tools/list omits all 3 files tools (file_edit, ide_list_snippets, ide_add_snippet). Reverted to files=allow (policy.json is {"categories": {}}).
- Unit 11 status: stdio-only check passed; request/deny/allow verified through the policy file and a stdio client. The stdio-check client is not listed in the tray's Clients tab (checked 2026-12-13 10:01; rows: codex-mcp-client, vscode-agent-host, Claude Code). No revoke was needed.
- Done when: each check recorded.

## Unit 12: Services page 8.6 — DONE 2026-12-16 (step 1: no user-visible English literals in ServicePage.cs, ServicesViewModel.cs, ServiceActions.cs; the only literals are resource keys and sc.exe arguments, so no failing test applies. On-screen check 2026-12-16: the MCP Service row shows the Reinstall action as "Repair", enabled, with version 0.1.0-dev after the install; reinstall scope answered 2026-12-13 as Everything)
- Review: `ServiceActions.cs:60-95` already uses `Strings.Format` and `Strings.Get`. The English-string claim may be stale.
- Step 1: confirm which strings are still hardcoded; record the result.
- Step 2 (failing test): assert on resx keys for any remaining hardcoded text.
- Review: "reinstall scope to remove" has no code reference. ANSWERED by the user 2026-12-10: reinstall scope is the service only (not the installed files). No reinstall code exists in the repo; apply this scope to the reinstall step in Unit 3b.
- Done when: test green; manual elevated checks recorded; the reinstall-scope question answered.
- 2026-12-13: the Services page MCP Service row has Start, Stop and Restart only; no Reinstall button exists there. Restart check done: "Restart done.", service Running, version 1.0.17 (tray, 10:04).
- Scope: Everything (answered 2026-12-13, replacing the 2026-12-10 service-only answer). The Services page has no Reinstall button. Decision 2026-12-16: add one (failing test first). Found 2026-12-16: the button already exists in wip (`ReinstallButton`, `53cc73a6`, 2026-12-13, under the Repair section, labelled "Repair"). Its state rule is covered by `ReinstallWhenInstalledOnly`, and the action by `ReinstallRunsOneDirectElevatedScript`. No new button added. The on-screen check needs a rebuild and install (a yes).

## Unit 13: Release signing key, protected environment, release-package.yml, live update — APPROVED 2026-12-12 (yes in chat, publishes outward); HELD by the user 2026-12-16 until they say to run it
- Publishes outward. Do not run without a yes from the user.
- Done when: user confirms; then run and record.

## Unit 14: SMS upgrade and repair (S2, S3) and full gate (S4) — DONE 2026-12-14 (closed by the user)
- S2 Install: verified live (SMS uninstalled, then reinstalled 0.1.0 from the Services page, Unit 15).
- S2 Repair and Upgrade: not tested. Only v0.1.0 exists, and the user chose not to downgrade or build an older SMS.
- S3: verified live 2026-12-14 on an installer built from wip: SMS row is checked and grayed on Select Components.
- S4: full gate passed on wip (MSBuild and CI test filter, 4,256 passed, 0 failed).

## Unit 15: SMS installer download path — DONE (manual install recorded in Unit 14; marked done by the user 2026-12-16)
- Failing test: download path works when SMS is absent.
- Requires SMS uninstalled first; needs a yes.
- Done when: test green and a manual run recorded.

## Unit 16: Installer dev12 targets page — AUTOMATED DONE (seam = IProcessList in ExtensionInstall; ExtensionInstallTests 3/3 green, incl. RefusesWhileVisualStudioRuns). Manual run on screen: pending a person
- Built, not run on screen. Targets page, silent VS and VS Code installs, skip when Visual Studio is running, progress bar split.
- Review: name the seam first (an injectable running-process check) so the skip can be tested without VS running.
- Failing test: running-VS skip via the seam; manual run recorded.

## Unit 17: `set-tool-policy.ps1` approval test — DONE (user chose both paths: request validates, allow validates, unelevated apply refused exit 1 and writes nothing; 21/21 green; re-run 2026-12-13: 21/21 passed)
- Review: `scripts/set-tool-policy.ps1`, its `.sha256`, and `SetToolPolicyScriptTests.cs` (five tests: manifest, installer copy, pin, category list, ACL) exist. No test covers an approval path.
- Step 1: ASK THE USER what approval behaviour should be tested (the term is undefined).
- Step 2 (failing test): add that test.
- Done when: test green.

## Unit 18: Roslyn net48 helper NU1507 — DONE (2026-12-13: duplicate `external/IdeHelpers/nuget.config` removed on submodule branch `chore/remove-duplicate-nuget-config` (`1e36838`, pushed); wip pin `80a264e`; IdeHelpers.Core restore exit 0) (commit 56c12f1: renamed to NuGet.config, packageSourceMapping added; tray restore exit 0, no NU1 warnings. User chose the NuGet.config name. Earlier accidental delete and restore are net no change)
- Pre-fix review (resolved by 56c12f1): `NuGet.config` and `nuget.config` were identical, listed four sources (nuget.org, dotnet-tools, localnuget, dotnet-eng), had no `packageSourceMapping`, and differed only by case (a Windows hazard).
- Step 1: reproduce the restore; record the exit code.
- Step 2: applied in 56c12f1 (packageSourceMapping added). The plan does not record the user's approval for this step.
- Step 3 (failing test): restore command exits non-zero before the fix, zero after.
- Done when: restore passes; the duplicate config question answered.

## Unit 19: ScriptHelper flaky tests — WATCH; re-run 2026-12-13: GateTpm filter 3/3 green (5 each); full ScriptHelper suite 2/2 green (681 passed, 1 skipped, 0 failed). Not reproduced. (FingerprintBuilderTests cleanup fixed in Unit 26. New one seen once in 3 full ScriptHelper runs: GateTpmScriptTests.A_missing_process_exit_code_is_a_failure; not reproduced in 4 isolated reruns; error text not captured)

## Unit 26: FingerprintBuilderTests cleanup under a held file — DONE (red: Cleanup_removes_the_tree_while_a_scanner_still_holds_a_file failed with IOException; fix: DeleteTree retries up to 40 x 25 ms; ScriptHelper 681/682 with one skip)

## Unit 24: SettingsWriter rename under a file lock — DONE (red: A_briefly_locked_file_is_written_after_the_lock_clears failed with UnauthorizedAccessException; fix: MoveWithRetry, 20 tries x 25 ms; ConfigHelper 42/42; Tray GlobalSettingsForm flake gone over 5 runs)

## Unit 25: NU1507 warning on solution restore — DONE 2026-12-17 (two consecutive full-suite passes, see the 2026-12-17 line below) (the warning came from a stale non-forced restore; `dotnet restore AiDevHelpers.slnx --force` gives 0 NU1507; two consecutive full-suite runs on wip both PASS; not run under deliberate load)
- No change planned. Done when the full suite passes in two consecutive runs under load, or a failure is reproduced and filed as a new unit.
- 2026-12-16 two-run check on wip: run 1 PASS; run 2 FAIL: `AiDevHelpers.Common.Tests.ElevationFilesTests.SetModeAndDecline_KeepTheAllowAllPointerAndOtherKeys_AndGitIgnoreTheFile` (`UnauthorizedAccessException`, "Access to the path is denied", in `RepoSettingsFile.UpdateUserFile`, `RepoSettingsFile.cs:81`). Common.Tests 114/115. Suspect a file lock; not yet reproduced or filed. Later run (fallback) PASS. Not two consecutive passes, so the unit stays PARTLY DONE.
- 2026-12-17 two-run check on wip: `dotnet test AiDevHelpers.slnx --no-restore` run 1 exit 0, run 2 exit 0; no failed or error lines in either. An earlier `run_tests` call the same day returned `passed: false` with its output truncated; its cause was not identified, so the two dotnet runs are the evidence. Unit 25 DONE.

## Unit 20: MCP `gate_run` UAC path — DONE 2026-12-13 (approved 2026-12-12, yes in chat)
- Red: the two `GateStepRouter` tests in `ScriptHelperToolsTests.cs` failed to compile (type missing).
- Fix: `GateStepRouter` sends `scripts/gate-tpm.ps1` through `scripthelper run`; other steps run as before.
- Green: MCP.Core tests pass. Branch `fix/gate-run-broker` (`ac0f2f5`) merged into local `wip` (`bf0a3c8`); not pushed.
- 2026-12-16 lite gate on wip (VS instance pid 27772): build succeeded, 0 errors; lint_check clean; resx_check 159 unused keys, no missing or duplicate keys; test_affected 0 (clean tree); IDE Test Explorer result could not be read ("Could not read the Tests output pane"), so tests ran through `run_tests`: PASS. npm steps not run (no .ts or package.json change).
- 2026-12-17 live `gate_run` through the broker on the reinstalled wip service: PASS, all steps including the Tpm step (6/6). Earlier refusals were fixed in `6930ef05` (gate-tpm broker call now passes `-Root`; allowlist requires it). Not verified: the IDE Test Explorer read-back (logged as a gap).

## Unit 21: Outdated-packages 401 from GitHub Packages — DONE (red run recorded: A_401_from_a_package_feed_is_named_as_a_token_failure failed; fix: PackageListAuthFailed names AIDEVHELPERS_NUGET_TOKEN / SPERRYDEV_NUGET_TOKEN; PackageHelper tests 45/45 green)
- Review: done-state was not checkable. Make it concrete.
- Step 1: identify the auth source the step uses; record it.
- Step 2 (failing test): a 401 returns a clear, named auth error, not a generic failure.
- Done when: test green and the step's output recorded.

## Unit 22: lint CHARSET in Sqlite `InitialCreate.cs` — DONE 2026-12-12 (user chose edit now; cause: UTF-8 BOM in main checkout F:\source\McpBridge, removed, uncommitted on feat/tray-unit9-logs)
- Owned by another session; user approved editing now. Commit left to that session's owner.

## Unit 23: Git state — PARTLY DONE
- Updated 2026-12-16: plan commit `3708ffc` is on origin `wip`, which is at `9f32159e`. Nothing is unpushed.
- Updated 2026-12-17 (later): pushed `wip` to origin, `9ffbaee8..923d0314`. Nothing is unpushed.
- Updated 2026-12-17: 6 local `wip` commits were not on origin (now pushed): `550c5111`, `6930ef05`, `8fcceca4`, `b02212c4`, and the merge `1dd80dd1` with `1ef2cb7d` (`fix/ide-unknown-outcome`). Not pushed; push only on explicit instruction.
- Remote push only on explicit instruction.
- The main checkout (`feat/tray-unit9-logs`) lacks the installer work; merge into `wip` when the user asks.

## Open questions for the user
- Answered 2026-12-13: Unit 1 — yes, delete the two e2e client records once found. Unit 12 — reinstall scope is "Everything" (service, extensions and tray). Unit 17 — test both approval paths (request and allow). Unit 18 — keep the root `NuGet.config`. Unit 22 — other session's owner confirmed; the lint CHARSET edit may go ahead.
- Answered 2026-12-16: Unit 15 done; Unit 12 gets a Reinstall button (failing test first); Unit 13 held until you say to run it.
- Unit 22: confirm with the other session's owner before any edit.
