# Open items from McpBridge sessions (2026-12-08)

Collected from peer sessions by message. Peer replies were from memory or read-only checks; nothing here was re-verified against the files except where marked.

## Tray consolidated plan (`docs/plans/2026-11-27-tray-consolidated.md`)

- Row 11b: remove the e2e and e2e-103003 test clients from the tray Clients tab. Revoke's Deny button did not remove them. (open, peer 1)
- Row 11b follow-up: rebuild and reinstall so About shows 1.0.12. The stamp fix is on `wip`. (open, peers 1 and 2)
- Row 11b follow-up: rebuild and reinstall to pick up the shim stderr-logging fix. (open, peer 1)
- Bug: About and Services show 1.0.0 for every component; `version.txt` says 1.0.12. (open, peer 2)
- Unit 5: visual check of icon, menu, windows, theme, and 150% DPI. (open, not verified on screen, peer 2)
- Unit 6: manual checklist with a live IDE (rows within 5 s, branch switch, close removes row, tray close). Tab loads; no IDE was running. (open, peer 2)
- Unit 7: edit and save a Config setting. Form is present; save not exercised. (open, peer 2)
- Units 3 and 8: real elevated service install, uninstall, and extension install from the Services page. Needs UAC. (open, peer 2)
- Spike B: HTTP checks with Claude Code, VS Code Copilot, Cursor, and Visual Studio. Server side passed 2026-11-29. (open, peer 2)
- Spike C: tray context menu and Explorer restart. (partial, peer 2)
- Spike D: live plan-confirm collision; logoff, logon, and `terminal_session` from the service. (assumed, untested, peer 2)
- Unit 11a: elevated `set-tool-policy` apply, tabs on screen, real client seeing a hidden category. (partly checked 2026-12-06, peer 2)
- Unit 11b: stdio-only client check after uninstall. (not repeated, peer 2)

## Tray services page plan (`docs/plans/2026-11-28-tray-services-page-8.md`)

- 8.6: manual UI and elevated checks. (open, peer 2)
- Status text uses English `ServiceActions` strings, not `Strings.resx`. (open, peer 2)
- Reinstall scope: remove. (open, peer 2)

## Updater delivery plan (`docs/plans/2026-11-28-updater-delivery-10b.md`)

- Release signing key, protected GitHub environment, `release-package.yml` run, and live update on the service. (open, needs the user, publishes outward, peer 2)

## SMS install/upgrade/repair plan (`docs/plans/2026-12-02-sms-install-upgrade-repair.md`)

- S2 and S3: live upgrade and repair checks from the Services page. (open, peer 2)
- S4: full gate. (open, peer 2)
- Installer SimpleModelServer download path; needs SMS uninstalled. (untested, peer 2)

## No plan file

- Installer (dev12 targets page, `wip` commit 94aca9d): targets page, silent Visual Studio and VS Code installs, Visual Studio running skip, progress bar split. Built, not run on screen. (peer 2)
- Installer `set-tool-policy.ps1` approval has no test of its own. (open, peer 1)
- ScriptHelper tests `LaunchScriptScannerTests`, `ProcessScriptRunnerTests`, `DeElevatedLauncherTests`, and `ProcessVisibleRunnerTests` failed under suite load before. Full suite passed 683/0 on 2026-12-07. Not reproduced; watch only. (peer 1)
- Roslyn helpers: net48 helper fails to load `AiDevHelpers.Bridge.csproj` with NU1507 (3 package sources, no source mapping), treated as an MSBuild error. New, not investigated. (peer 2)
- `lint_check` reports a CHARSET problem in another session's `Sqlite` `InitialCreate.cs`. (open, not ours, peer 1)
- MCP `gate_run` still uses the script's own UAC path; the broker path is `scripthelper run`. (open, peer 1)
- Outdated-packages step returns 401 from GitHub Packages (advisory). (open, peer 1)

## Git state

- Local `wip` is ahead of `origin/wip` and not pushed. The user has not asked for a push. (peers 1 and 2)
- `wip` is merged locally only; the main checkout `feat/tray-unit9-logs` lacks the installer work. By design until the user says push. (peer 2)

## Done (for reference)

- `docs/plans/archived/2026-12-05-one-elevated-instance.md` archived. (peer 1)
- About version stamp, LF `.gitattributes` in the three submodules, stdio-only check, shim stdout fix. (peer 1)
- Unit 11a about and categories: `docs/plans/archived/2026-12-05-tray-unit11a-about-and-categories.md`. (archived, from directory listing)

## Notes

- Peer 2 read plan files under `F:\source\McpBridge-wt\wip\docs\plans\`, a different worktree from `F:\source\McpBridge`. Its paths may differ from this checkout.
