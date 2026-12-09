# Implementation plan: open items from McpBridge sessions (2026-12-09)

Source: `docs/open-items-2026-12-08.md` (on `wip`, commit 15c8f43). Scope: all open items, per the user's answer on 2026-12-09.

Rules for every unit:
- Failing test first, red run recorded in the unit. If a unit is manual or live-only, the done-state is a checked list with date and evidence.
- Branch from `wip`; finished work merges into local `wip`. No push to remote unless the user says so. Never push `main` or `dev`.
- Lite gate before each commit. Full gate before any PR to `dev` or `main`.
- Hold units marked NEEDS USER; do not run outward-facing steps without a yes.

Status legend: TODO, IN PROGRESS, DONE, HELD.

## Unit 1: Remove e2e test clients from tray Clients tab (row 11b) — TODO
- Failing test: Revoke with Deny does not remove the client; add a test that Revoke removes the client from the list and config.
- Done when: `e2e` and `e2e-103003` are gone from the Clients tab after restart; test green.

## Unit 2: About and Services version stamp shows 1.0.0 — TODO
- Failing test: every component stamp equals `version.txt` (1.0.12).
- Done when: About and Services show 1.0.12 in the built package; test green. The stamp fix is reported on `wip`; confirm it is present before writing new code.

## Unit 3: Rebuild and reinstall package (About 1.0.12, shim stderr logging) — TODO
- Depends on: Units 1 and 2.
- Failing test: shim writes stderr to the log (test first).
- Done when: rebuilt package installed from `wip`; About shows 1.0.12; shim stderr appears in the log.
- Needs the install step: confirm before running an installer.

## Unit 4: Tray visual checks (Unit 5) — HELD
- Manual: icon, menu, windows, theme, 150% DPI.
- Done when: checklist recorded with screenshots or notes. Needs a person at the screen.

## Unit 5: Live IDE checklist (Unit 6) — TODO
- Manual with a running IDE: rows appear within 5 s, branch switch updates, close removes the row, tray close.
- Done when: each row checked with evidence. Start a VS and VS Code instance first.

## Unit 6: Config form save (Unit 7) — TODO
- Failing test: edit and save a setting round-trips through `ConfigHelper`.
- Done when: test green; manual save checked in the tray.

## Unit 7: Elevated service install, uninstall, extension install (Units 3 and 8) — HELD
- Needs UAC and a person. Run after Unit 3.
- Done when: install, uninstall, and extension install from the Services page each recorded.

## Unit 8: HTTP client checks (Spike B) — HELD
- Clients: Claude Code, VS Code Copilot, Cursor, Visual Studio. Server side passed 2026-11-29.
- Done when: each client connects or a failure is recorded. HTTP stays opt-in until verified.

## Unit 9: Tray context menu and Explorer restart (Spike C) — TODO
- Manual check; done when recorded.

## Unit 10: Logoff, logon, terminal_session from service (Spike D) — HELD
- Assumed, untested. Needs a logoff and logon.
- Done when: result recorded; if it fails, record it and stop the service-based path.

## Unit 11: Unit 11a and 11b remaining checks — TODO
- Elevated `set-tool-policy` apply, tabs on screen, real client seeing a hidden category; stdio-only check after uninstall.
- Failing test first for set-tool-policy (see Unit 17).
- Done when: each check recorded.

## Unit 12: Services page 8.6 — TODO
- Failing test: status text uses `Strings.resx`, not English `ServiceActions` strings.
- Also: reinstall scope to remove.
- Done when: test green; manual elevated checks recorded.

## Unit 13: Release signing key, protected environment, release-package.yml, live update — HELD (NEEDS USER)
- Publishes outward. Do not run without a yes from the user.
- Done when: user confirms; then run and record.

## Unit 14: SMS upgrade and repair (S2, S3) and full gate (S4) — TODO
- Live upgrade and repair checks from the Services page; full gate.
- Done when: S2, S3, S4 recorded.

## Unit 15: SMS installer download path — TODO
- Failing test: download path works when SMS is absent.
- Requires SMS uninstalled first; confirm before uninstalling.
- Done when: test green and a manual run recorded.

## Unit 16: Installer dev12 targets page — TODO
- Built, not run on screen. Targets page, silent VS and VS Code installs, skip when Visual Studio is running, progress bar split.
- Failing test first for the running-VS skip; manual run recorded.

## Unit 17: `set-tool-policy.ps1` approval test — TODO
- Failing test: approval path has its own test.
- Done when: test green.

## Unit 18: Roslyn net48 helper NU1507 — TODO
- Failing test: helper restores with the three package sources mapped, NU1507 not an error.
- Fix: add source mapping; verify the build.

## Unit 19: ScriptHelper flaky tests — WATCH
- No change planned. Done when the full suite passes in two consecutive runs under load, or a failure is reproduced and filed as a new unit.

## Unit 20: MCP `gate_run` UAC path — TODO
- Failing test: `gate_run` uses the broker path (`scripthelper run`).
- Done when: test green.

## Unit 21: Outdated-packages 401 from GitHub Packages — TODO
- Investigate the auth source; failing test for the 401 handling.
- Advisory step; done when the step reports a clear auth error or passes.

## Unit 22: lint CHARSET in Sqlite `InitialCreate.cs` — HELD (not ours)
- Owned by another session. Do not edit until the owner confirms.

## Unit 23: Git state — DONE for push; HELD for remote
- Local `wip` matches origin (`15c8f43`). Remote push only on explicit instruction.
- The main checkout (`feat/tray-unit9-logs`) lacks the installer work; merge into `wip` when the user asks.

## Open questions for the user
- Units 13 and 22: confirm before running or touching.
- Unit 7 and 10: confirm before running UAC or logoff steps.
- Unit 15: confirm before uninstalling SMS.
