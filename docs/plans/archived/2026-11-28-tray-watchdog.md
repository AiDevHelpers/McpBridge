# Plan: tray watchdog and quit

Date: 2026-11-28. Status: draft, reviewed (Sonnet, read-only, claims checked against code), not approved.

## Goal

The AiDevHelpers service keeps the tray running in each user's session. If the tray dies, the service relaunches it with bounded backoff. The tray's right-click Quit tells the service not to relaunch it until that user's next logon.

## Current state (from code)

- The Host service (`src/Tray/Host`, LocalSystem, service name `AiDevHelpers`) supervises `AiDevHelpers.MCP.Http` in the user's session through `ISessionLauncher` / `WindowsSessionLauncher` and restarts it with backoff (`McpSupervisor`, `Program.cs`). It does not supervise the tray. `McpSupervisor` falls back to `FindFirstLoggedOnSession` through `SessionChoice`.
- The tray's Exit item is an inline lambda in `TrayApp.BuildMenu` (`TrayApp.cs:185-189`): `AllowClose()` then `Application.Current.Shutdown()`. It tells the service nothing. Other exit paths exist (window close, `StatusWindow`), so only the menu item is the quit signal.
- `RunAtLogin` exists (`RunAtLogin.cs:40`) but nothing calls `Enable`. No Run key is written today.
- `CrashLoopGuard` (tray side, file under `%LOCALAPPDATA%`, `TrayEntry.cs`) trips after 3 crashes in 5 minutes, shows a MessageBox and exits with code 1. The service cannot read `%LOCALAPPDATA%` for another user.
- One tray per user: `Mutex Local\AiDevHelpers.Tray` (`TrayEntry.cs:10-20`).
- `ServiceStatus` (tray) only reads SCM state.
- `McpHold` exists in the Host for the update hold.

## Decisions

1. **Quit goes over a named pipe to the service.** The tray sends `quit` with its session id and SID. The service writes the quit record itself, under `%ProgramData%\AiDevHelpers\tray-quit\`, which only SYSTEM and Administrators can write. A standard user never touches the folder, so there is no shared-file ACL problem and no forged flag. The pipe's ACL allows only the caller's SID to send. If the pipe is down, Quit still exits, and the tray logs that the service was not told.
2. **Quit record key.** One file per user SID, holding the logon time (`WTSLogonTime`) of the session that quit. The record covers only sessions that logged on at or before that time, so a reused session id after logoff or reboot does not inherit it.
3. **Clear on logoff.** The service handles `SERVICE_CONTROL_SESSIONCHANGE` and deletes the user's record on `SessionLogoff`. The logon-time check (decision 2) is the backstop if a logoff is missed.
4. **Watchdog lives in the service.** A new hosted service, `TrayWatchdog`, beside `McpSupervisor`. It polls every 10 seconds and, for each active session from `SessionChoice` (all active sessions, so RDP users are covered), launches the tray when: no tray runs in that session, the session has no quit record, and the update hold (`McpHold`) is not active.
5. **Tray running check.** Match process name, exe path under the install folder, and session id. A tray that exists but does not respond is handled by a heartbeat: the tray updates a timestamp in its own status file every 15 seconds, and the watchdog treats no heartbeat for 60 seconds as hung, then kills and relaunches it. This is in scope for unit 2.
6. **Exit code that means "do not relaunch".** `CrashLoopGuard` trip exits with a reserved code (`3`). The watchdog does not relaunch on that code and logs it. The guard's MessageBox still appears once per trip, not once per relaunch.
7. **Backoff.** Relaunch delays: 5 s, 15 s, 60 s, 5 min. A run that stays up for 10 minutes resets the schedule, as `McpSupervisor` does with `HealthyRun`. After 5 relaunches inside 10 minutes the watchdog gives up for that session and logs a warning. It re-arms at that user's next logon.
8. **Launch failures and fast logon.** A null return from `ISessionLauncher.Start` counts as a failed relaunch, as in `McpSupervisor`. If the session vanished between poll and launch, nothing is counted. After a session appears, wait 5 seconds before the first launch so the shell and notification area are up.
9. **Run key.** Not wired. The watchdog is the only logon starter. `RunAtLogin` stays unused and is not deleted in this unit.
10. **Tray exe path.** New setting `Tray:Exe` in the Host config, defaulting to the install folder. The installer must stage the tray there.
11. **Service stopped.** Nothing restarts the tray. Same as today.

## Units

### Unit 1: quit over the pipe (tray side)

- `QuitClient` in `src/Tray/Tray/src`: sends `quit` on the service pipe with the session id and SID. Times out after 2 seconds.
- `ExitTray` lambda sends quit, then exits. A failed send is logged; Quit still exits.
- Heartbeat writer: a timestamp in the tray's status file every 15 seconds.
- `CrashLoopGuard` trip exits with code 3.
- Tests: the quit message content; Quit exits when the pipe is down; the heartbeat cadence; exit code 3 on a guard trip.

Done when: tests pass and a manual Quit reaches the service.

### Unit 2: watchdog (service side)

- `TrayWatchdog` hosted service in `src/Tray/Host/src`. Pipe server for `quit` (ACL: caller SID only). Quit record store under `%ProgramData%\AiDevHelpers\tray-quit\`. `SERVICE_CONTROL_SESSIONCHANGE` handling. Heartbeat check.
- Tests, with fake clock, fake launcher and fake session list: launches when no tray runs; no launch while running; no launch while a quit record covers the session; logoff clears the record; logon-time mismatch ignores a stale record; exit code 3 does not relaunch; heartbeat timeout kills and relaunches; backoff schedule and reset after a healthy run; give-up after 5 in 10 minutes and re-arm at logon; null `Start` counts as a failure; no launch while `McpHold` is active; a second tray started by hand is left alone.

Done when: tests pass, and a live check shows a killed tray relaunched, Quit staying quit until logoff, and a hung tray relaunched.

### Unit 3: docs, packaging, gate

- Update the tray docs and `CHANGELOG.md`. Add the `Tray:Exe` setting to the installer.
- Lite gate. Full gate before any PR to `dev` or `main`.

## Verification

- Non-admin user: Quit works; the user cannot read or write another user's record.
- Live: kill the tray and see it relaunch; Quit and see it stay closed; log off and on and see it return; RDP session gets its own tray; a hung tray is restarted; a crash-guard trip does not loop.
- Unit tests per unit.

## Open items (for you)

- Branch: push-only, or a PR into `wip`? Your global rule says no PR to `wip` unless asked. The McpBridge CLAUDE.md says merge units into `wip`.
