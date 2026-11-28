# Plan: tray watchdog and quit

Date: 2026-11-28. Status: implementation plan, not approved. Reviewed twice (Sonnet, read-only, claims checked against code); findings folded in below.

## Goal

The AiDevHelpers service keeps the tray running in each user's session. If the tray dies, the service relaunches it with bounded backoff. The tray's right-click Quit tells the service not to relaunch it until that user's next logon.

## Current state (from code)

- The Host service (`src/Tray/Host`, LocalSystem, service name `AiDevHelpers`) supervises `AiDevHelpers.MCP.Http` in one user session through `ISessionLauncher` / `WindowsSessionLauncher` and restarts it with backoff (`McpSupervisor`, `Program.cs`). It does not supervise the tray.
- `SessionChoice.Choose` returns ONE session (console user, else first logged-on). There is no helper that lists all active sessions. `UserSession` (`src/Helpers/WindowsSession/src/UserSession.cs`) has `ActiveConsoleSession`, `GetUserSid`, `FindFirstLoggedOnSession` only.
- `RestartBackoff` (`Program.cs:70`) has a fixed delay table (1 s to 60 s) and `MaxFailures = 8`. `McpSupervisor.HealthyRun` is 1 minute. Neither is parameterised.
- `McpHold` (`McpHold.cs`) is MCP.Http specific: it tracks one `Process`, and the supervisor kills it while held. It is not a general signal.
- The tray's Exit item is an inline lambda in `TrayApp.BuildMenu` (`TrayApp.cs:185-189`): `AllowClose()` then `Application.Current.Shutdown()`. It tells the service nothing. Other exit paths exist (window close, `StatusWindow`), so only the menu item is the quit signal.
- A Run key IS written today. `installer/AiDevHelpers.iss:38` writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\AiDevHelpers` (flag `uninsdeletevalue`). The installer runs as an administrator, so the value lands only in the installing admin's hive; other users never get it. (An earlier draft of this plan said no Run key was written; that was wrong.) `RunAtLogin` (`RunAtLogin.cs:40`) exists but nothing calls `Enable`. The iss header comment (line 3) also says the tray starts from the per-user Run value.
- `CrashLoopGuard` (tray side, file under `%LOCALAPPDATA%`, `TrayEntry.cs:22`) trips after 3 crashes in 5 minutes, shows a MessageBox and `TrayEntry.Run` returns 1 (`TrayEntry.cs:30`). The service cannot read `%LOCALAPPDATA%` for another user.
- One tray per user: `Mutex Local\AiDevHelpers.Tray` (`TrayEntry.cs:10-20`).
- `ServiceStatus` (tray) only reads SCM state.
- Test projects: `src/Tray/Host/tests/AiDevHelpers.Host.Tests.csproj`, `src/Tray/Tray/tests/AiDevHelpers.Tray.Tests.csproj`, `src/Helpers/WindowsSession/tests`.

## Decisions

1. **Quit goes over a named pipe to the service.** The tray sends `quit`. The service identifies the caller from the pipe, not the message body: `GetNamedPipeClientSessionId` for the session and the impersonated client token for the SID. The service writes the quit record itself under `%ProgramData%\AiDevHelpers\tray-quit\` (SYSTEM and Administrators write only), so there is no shared-file ACL problem and no forged flag. Any authenticated local user may connect; the server ignores any session or SID in the body.
2. **Quit send failure.** If the pipe send fails, the tray retries once, within a 2 s total budget, then shows a toast "service not reachable; Quit will not stick" and exits anyway.
3. **Quit record key.** One file per user SID, holding the logon time (`WTSLogonTime`) of the session that quit. The record covers only sessions that logged on at or before that time, so a reused session id after logoff or reboot does not inherit it.
4. **Clear on logoff (polling only in v1).** The watchdog's 10 s poll lists all sessions. When a session that had a quit record's SID is gone from the list (not merely disconnected), the record is deleted. The logon-time check (decision 3) is the backstop. SCM `SERVICE_CONTROL_SESSIONCHANGE` is an optional later optimisation; if ever used it needs the `WindowsServiceLifetime` hookup (accept session-change control codes) and is not part of this plan.
5. **Started message re-arms.** When a user starts the tray by hand while a quit record exists, the tray sends `started` over the same pipe on startup. The service clears that user's quit record (user intent re-arms the watchdog). The `started` message is sent by every tray start; it is a no-op when no record exists.
6. **Watchdog lives in the service.** New hosted service `TrayWatchdog` beside `McpSupervisor`. It runs ONE 10 s poll over `UserSession.ListActiveSessions()` (new, behind an `ISessionList` seam so tests fake it) and keeps per-session state (backoff step, consecutive failures, give-up, last start time, hold) in a dictionary keyed by session id. All active sessions with a user SID are covered, so RDP users get a tray. A session launches the tray when: no tray runs in it, no quit record covers it, the tray hold is not active, the session is not in give-up, and its backoff delay has passed.
7. **Tray running check.** Match process name, exe path under the install folder, and session id. A tray that exists but does not respond is detected two ways: (a) heartbeat, written by the tray from its UI thread (`DispatcherTimer`, 15 s) so a blocked UI stops it; the service treats no heartbeat for 60 s as hung; (b) the service also checks the tray's main window with `IsHungAppWindow` / `Process.Responding`. Either signal, hung means kill and relaunch (counts as a failure). Heartbeat file: `%ProgramData%\AiDevHelpers\tray\<sid>\heartbeat`. The service creates `tray\<sid>\` when it first sees the session, ACL: that user Modify, SYSTEM FullControl, nobody else. Not `%LOCALAPPDATA%` (the service cannot read it). Note: check (b) may not work across sessions from session 0; unit 7 verifies this, and if it fails, (a) stands alone.
8. **Exit code 3 means "do not relaunch".** The `CrashLoopGuard` trip makes `TrayEntry.Run` return 3 (today it returns 1) and `Main` pass it through. The code is one shared constant (`TrayExitCodes.CrashGuardTripped = 3`) in a small shared project referenced by both Tray and Host. The watchdog does not relaunch on it, logs it, and treats that session as given up until the user's next logon (or a `started` message). The guard's MessageBox still appears once per trip.
9. **Backoff.** Delays 5 s, 15 s, 60 s, then capped at 5 min. Give up after 5 consecutive failures (the same style as `McpSupervisor`'s `MaxFailures`, not a time window). A run that stays up 10 minutes resets the count. Implementation reuses `RestartBackoff` with a delay-table parameter; no second copy. Give-up re-arms at that user's next logon (session leaves and re-enters the list, or a `started` message).
10. **Launch failures and fast logon.** A null return from `ISessionLauncher.Start` counts as a failure, as in `McpSupervisor`. If the session vanished between poll and launch, nothing is counted. After a session first appears, wait 5 s before the first launch so the shell and notification area are up. A session that is listed but not `WTSActive` (disconnected RDP) gets no launch, no failure count, and keeps its quit record.
11. **Run key: the watchdog is the sole logon starter.** Remove the `[Registry]` Run line from `AiDevHelpers.iss` (and fix the header comment). The install also deletes any stale `HKCU\...\Run\AiDevHelpers` value for the installing user (installer-time `[Code]` or `[InstallDelete]`-style registry deletion with `deletevalue`). Other users' hives are not touched; they never had it. `RunAtLogin` stays unused and is not deleted in this plan.
12. **Tray exe path.** New setting `Tray:Exe` in the Host config, defaulting to `AiDevHelpers.Tray.exe` beside the Host exe. The installer already stages the tray there; unit 10 checks it.
13. **Update hold.** The watchdog also stands down while the update path replaces `AiDevHelpers.Tray.exe`. Use a separate signal, `TrayHold` (same `Hold`/`Release`/`IsHeld` shape as `McpHold`, no process tracking), NOT `McpHold`: `McpHold` makes the MCP supervisor kill MCP.Http and the update waits on its process, which the tray swap must not trigger. The update path (`StagedUpdateWatcher` / `StartupUpdateService`) holds both. While held the watchdog does not launch, does not count a failure, and does not kill a running tray (the updater stops it itself).
14. **Service stopped.** Nothing restarts the tray. Same as today.

## Units

Order is fixed. Each unit is one reviewable commit, red test first (record the red run in the unit notes), lite gate before the commit. Unit 3 and 4 onward use fakes; no real sessions in unit tests.

### Unit 1: shared constants and exit code 3

- Create `src/Tray/Contracts` (project `AiDevHelpers.Tray.Contracts`): `TrayExitCodes.CrashGuardTripped = 3`, `TrayPipe.Name`, message types (`quit`, `started`) with their wire format. Referenced by Tray and Host.
- `TrayEntry.Run` returns `TrayExitCodes.CrashGuardTripped` on a guard trip; `Main` passes it through.

Failing test first, `src/Tray/Tray/tests/TrayEntryExitCodeTests.cs`:
- `GuardTrip_ReturnsCrashGuardTrippedCode`
- `CrashGuardTrippedCode_IsThree`
- `NormalExit_ReturnsZero`

And `src/Tray/Contracts/tests/TrayMessageTests.cs`:
- `Quit_RoundTrips`, `Started_RoundTrips`, `UnknownVerb_IsRejected`

Done when: tests pass red-to-green, both projects build referencing the one constant (grep finds no literal `3` exit in `TrayEntry.cs`).

### Unit 2: installer stops writing the Run key

- Remove `installer/AiDevHelpers.iss:38` and fix the header comment (line 3). Add a deletion of the stale `HKCU` Run value `AiDevHelpers` for the installing user.
- Interim note: from this unit until unit 5 lands, a fresh install does not start the tray at logon. This is a work branch; nothing is released until unit 10.

Failing test first, `src/Tray/Host/tests/InstallerScriptTests.cs` (reads the `.iss` text):
- `Installer_HasNoRunKeyRegistryLine`
- `Installer_DeletesStaleRunValue`
- `Installer_HeaderDoesNotClaimRunValue`

Done when: tests pass; if Inno Setup is available, a compile of the script succeeds; a manual install over a machine with the old value leaves no `Run\AiDevHelpers` in the installing user's hive.

### Unit 3: `UserSession.ListActiveSessions`

- `src/Helpers/WindowsSession/src`: `UserSession.ListSessions()` over `WTSEnumerateSessionsW` (add P/Invoke to `NativeMethods.cs`, free with `WTSFreeMemory`), returning id, `WTS_CONNECTSTATE_CLASS`, SID (null if none), `WTSLogonTime`. `ListActiveSessions()` filters `WTSActive` and a non-null user SID. Both go behind `ISessionList` in `src/Tray/Host/src` so the watchdog takes a fake.
- Pure filter/mapping logic is separated from the native call so it is unit-testable.

Failing test first, `src/Helpers/WindowsSession/tests/SessionListTests.cs`:
- `Filter_KeepsActiveWithSid`
- `Filter_DropsDisconnected`
- `Filter_DropsActiveWithoutSid` (the services session 0)
- `Filter_EmptyList_ReturnsEmpty`
- `Live_ListContainsCurrentSession` (Windows-only smoke test, the current process session is present)

Done when: tests pass; live test shows the current interactive session in the list.

### Unit 4: tray backoff schedule

- `RestartBackoff.Next` gets an overload taking a delay table and max failures (existing signature keeps its table and behaviour). Add `TrayBackoff` constants: delays 5 s, 15 s, 60 s, 300 s (capped), `MaxFailures = 5`, `HealthyRun = 10 min`.

Failing test first, extend `src/Tray/Host/tests/SupervisorPolicyTests.cs` or add `TrayBackoffTests.cs`:
- `Schedule_Is5s15s60s5min`
- `Schedule_CapsAt5min`
- `Next_AfterFiveFailures_ReturnsNullToGiveUp`
- `Next_ZeroFailures_ReturnsZero`
- `McpSchedule_Unchanged` (existing `ProjectTests` assertions still pass)

Done when: new and existing backoff tests pass.

### Unit 5: watchdog core (process check, per-session state, launch loop)

- `TrayProcessCheck` (name, path under install folder, session id; behind `ITrayProcessList` seam). `TrayWatchdog` hosted service registered in `Program.cs` with `Tray:Exe`. Per-session dictionary state, one 10 s poll, injectable clock and delay. Exit-code-3 handling, null-launch failure, 5 s fast-logon wait, vanished-session no-count, disconnected sessions skipped, give-up and re-arm at logon, 10-minute healthy reset. No pipe, no quit store, no heartbeat yet (a `TrayHold` stub with `IsHeld` is added in unit 9; here the dictionary has the hold flag wired to a constant false).

Failing test first, `src/Tray/Host/tests/TrayWatchdogTests.cs`, fake clock, fake launcher, fake `ISessionList`, fake process list:
- `LaunchesWhenNoTrayRuns`
- `DoesNotLaunchWhileTrayRuns`
- `ManualSecondTray_IsLeftAlone`
- `TracksEachSessionSeparately` (two active sessions, one has a tray)
- `WaitsFiveSecondsAfterSessionAppears`
- `NullStart_CountsAsFailure`
- `SessionVanishedBeforeLaunch_CountsNothing`
- `DisconnectedSession_NoLaunchNoCount`
- `BackoffDelaysBetweenRelaunches_5s_15s_60s`
- `GivesUpAfterFiveConsecutiveFailures`
- `GiveUp_ReArmsOnNextLogon`
- `HealthyRunOfTenMinutes_ResetsFailures`
- `ExitCodeThree_DoesNotRelaunch`
- `ExitCodeThree_RearmsOnNextLogon`

Done when: tests pass; live check: with the Run key gone (unit 2), a logon starts the tray and `taskkill` of the tray relaunches it with the 5 s then 15 s delays in the service log.

### Unit 6: quit record store and pipe server

- `TrayQuitStore` (`%ProgramData%\AiDevHelpers\tray-quit\<sid>`, logon-time value; folder ACL SYSTEM and Administrators only). `TrayPipeServer` hosted service on `TrayPipe.Name`: caller session via `GetNamedPipeClientSessionId`, SID via `RunAsClient`/impersonated token; body session and SID are ignored. Handles `quit` (write record with that session's `WTSLogonTime`) and `started` (delete that SID's record, clear give-up). Watchdog consults the store, and clears records when the SID has no session in the full list.

Failing test first, `src/Tray/Host/tests/TrayQuitTests.cs` (store and server logic behind `IPipeCaller` seam; one real-pipe test):
- `Quit_WritesRecordForCallerSidNotBodySid`
- `Quit_UsesCallerSessionNotBodySession`
- `Watchdog_NoLaunchWhileRecordCoversSession`
- `StaleRecord_OlderSessionLogonTime_DoesNotCoverNewerLogon`
- `RecordCleared_WhenSessionGoneFromList`
- `RecordKept_WhenSessionDisconnected`
- `Started_ClearsQuitRecord`
- `Started_WhenQuit_WatchdogLaunchesAgain`
- `Started_WithNoRecord_IsNoOp`
- `UnknownVerb_Ignored`
- `RealPipe_QuitFromTestProcess_WritesRecord`
- `Folder_AclExcludesStandardUsers` (Windows-only, checks the DACL)

Done when: tests pass; live check: Quit leaves a record, the tray stays down, logoff and logon brings it back, a non-admin user cannot read or write `tray-quit`.

### Unit 7: heartbeat and hang probe (service side)

- `TrayHeartbeatProbe`: creates `%ProgramData%\AiDevHelpers\tray\<sid>\` with the ACL from decision 7, reads the heartbeat file timestamp, flags hung after 60 s without update (grace period after launch). Optional window check via `IsHungAppWindow` / `Process.Responding` behind a seam. Hung: kill, count a failure, relaunch by the normal backoff.

Failing test first, `src/Tray/Host/tests/TrayHeartbeatTests.cs`:
- `FreshHeartbeat_NotHung`
- `NoHeartbeatFor60s_IsHung`
- `NoHeartbeatYetWithinGracePeriod_NotHung`
- `Hung_KillsAndRelaunches`
- `Hung_CountsAsFailure`
- `HungWindow_WithFreshHeartbeat_IsHung` (window seam says hung)
- `WindowCheckUnavailable_FallsBackToHeartbeatOnly`
- `FolderAcl_UserModify_SystemFullControl_NoOthers` (Windows-only)

Done when: tests pass; the open item on cross-session window checks is answered in this unit and recorded in the plan.

### Unit 8: tray side (quit client, started message, heartbeat writer)

- `QuitClient` in `src/Tray/Tray/src`: sends `quit` on `TrayPipe.Name`; one retry inside a 2 s total budget; on failure raises a toast "service not reachable; Quit will not stick". `ExitTray` calls it, then exits regardless.
- `started` sent once at tray startup (best effort, no toast on failure).
- `HeartbeatWriter`: `DispatcherTimer` on the UI thread, every 15 s, writes the heartbeat file under `%ProgramData%\AiDevHelpers\tray\<sid>\`. A failed write is logged, not fatal.

Failing test first, `src/Tray/Tray/tests/QuitClientTests.cs` and `HeartbeatWriterTests.cs`:
- `Quit_SendsQuitMessage`
- `Quit_PipeDown_RetriesOnceThenToasts`
- `Quit_PipeDown_StillExits`
- `Quit_TotalBudgetIsTwoSeconds` (fake clock)
- `Started_SentAtStartup`
- `Started_PipeDown_NoToast`
- `Heartbeat_WritesEvery15Seconds` (fake timer)
- `Heartbeat_RunsOnUiThread` (timer is a `DispatcherTimer`, asserted through the factory seam)
- `Heartbeat_WriteFailure_DoesNotThrow`
- `OnlyMenuExit_SendsQuit` (window close and `StatusWindow` close do not)

Done when: tests pass; live check: Quit with the service running reaches it, Quit with the service stopped shows the toast, and a tray blocked on the UI thread (debugger pause) is killed and relaunched about 60 s later.

### Unit 9: update hold

- `TrayHold` in `src/Tray/Host/src` (`Hold`, `Release`, `IsHeld`). The update path holds it around the tray exe replacement in `StagedUpdateWatcher`/`StartupUpdateService`. Watchdog reads it (replaces the unit 5 constant).

Failing test first, `src/Tray/Host/tests/TrayHoldTests.cs`:
- `Held_WatchdogDoesNotLaunch`
- `Held_NoFailureCounted`
- `Held_RunningTray_NotKilled`
- `Released_WatchdogLaunchesAtNextPoll`
- `UpdateReplace_HoldsTrayHold_AndReleasesAfter` (update-path test with fakes, including release when the update throws)
- `McpHold_NotUsedForTray` (holding `TrayHold` does not stop MCP.Http)

Done when: tests pass; live check: a staged update replacing the tray exe does not race a relaunch.

### Unit 10: docs, packaging, gate

- Update the tray docs and `CHANGELOG.md`. Confirm `Tray:Exe` default resolves in the installed layout and the installer stages the tray beside the Host. Lite gate. Full gate before any PR to `dev` or `main`.

Failing test first, `src/Tray/Host/tests/TrayConfigTests.cs`:
- `TrayExe_DefaultsBesideHostExe`
- `TrayExe_Setting_Overrides`

Done when: tests pass, lite gate green, CHANGELOG entry present.

## Files per unit

| Unit | Create | Change |
|---|---|---|
| 1 | `src/Tray/Contracts/AiDevHelpers.Tray.Contracts.csproj`, `src/Tray/Contracts/TrayExitCodes.cs`, `src/Tray/Contracts/TrayPipe.cs`, `src/Tray/Contracts/tests/TrayMessageTests.cs`, `src/Tray/Tray/tests/TrayEntryExitCodeTests.cs` | `src/Tray/Tray/src/TrayEntry.cs`, `src/Tray/Tray/src/AiDevHelpers.Tray.csproj`, `src/Tray/Host/src/AiDevHelpers.Host.csproj`, solution file |
| 2 | `src/Tray/Host/tests/InstallerScriptTests.cs` | `installer/AiDevHelpers.iss` |
| 3 | `src/Tray/Host/src/ISessionList.cs`, `src/Helpers/WindowsSession/tests/SessionListTests.cs` | `src/Helpers/WindowsSession/src/UserSession.cs`, `src/Helpers/WindowsSession/src/NativeMethods.cs`, `src/Helpers/WindowsSession/src/Resources/Strings.resx` if new messages |
| 4 | `src/Tray/Host/tests/TrayBackoffTests.cs` | `src/Tray/Host/src/Program.cs` (`RestartBackoff`) |
| 5 | `src/Tray/Host/src/TrayWatchdog.cs`, `src/Tray/Host/src/TrayProcessCheck.cs`, `src/Tray/Host/tests/TrayWatchdogTests.cs` | `src/Tray/Host/src/Program.cs` (registration) |
| 6 | `src/Tray/Host/src/TrayQuitStore.cs`, `src/Tray/Host/src/TrayPipeServer.cs`, `src/Tray/Host/tests/TrayQuitTests.cs` | `src/Tray/Host/src/TrayWatchdog.cs`, `src/Tray/Host/src/Program.cs`, `src/Helpers/WindowsSession/src/NativeMethods.cs` (pipe client session id) |
| 7 | `src/Tray/Host/src/TrayHeartbeatProbe.cs`, `src/Tray/Host/tests/TrayHeartbeatTests.cs` | `src/Tray/Host/src/TrayWatchdog.cs`, `src/Helpers/WindowsSession/src/NativeMethods.cs` if `IsHungAppWindow` is added |
| 8 | `src/Tray/Tray/src/QuitClient.cs`, `src/Tray/Tray/src/HeartbeatWriter.cs`, `src/Tray/Tray/tests/QuitClientTests.cs`, `src/Tray/Tray/tests/HeartbeatWriterTests.cs` | `src/Tray/Tray/src/TrayApp.cs` (Exit item, startup `started`) |
| 9 | `src/Tray/Host/src/TrayHold.cs`, `src/Tray/Host/tests/TrayHoldTests.cs` | `src/Tray/Host/src/TrayWatchdog.cs`, `src/Tray/Host/src/StagedUpdateWatcher.cs`, `src/Tray/Host/src/StartupUpdateService.cs`, `src/Tray/Host/src/Program.cs` |
| 10 | `src/Tray/Host/tests/TrayConfigTests.cs` | tray docs under `docs/`, `CHANGELOG.md`, Host `appsettings` (`Tray:Exe`), `installer/AiDevHelpers.iss` if staging needs a fix |

Tests from the plan live in the existing Host, Tray and WindowsSession test projects; unit 1 adds one test project for Contracts. Exact file names may shift to match local naming at implementation; the unit list does not.

## Verification

- Non-admin user: Quit works; the user cannot read or write another user's quit record or heartbeat folder.
- Live: kill the tray and see it relaunch with backoff; Quit and see it stay closed; start it by hand after Quit and see the watchdog resume; log off and on and see it return; an RDP session gets its own tray; a disconnected RDP session keeps its quit record; a hung tray is restarted; a crash-guard trip does not loop; an update replacing the tray exe does not race a relaunch.
- Unit tests per unit; lite gate before each commit.

## Open items (for you)

- Branch: push-only, or a PR into `wip`? Your global rule says no PR to `wip` unless asked. The McpBridge CLAUDE.md says merge units into `wip`.
- Unit 7: whether `IsHungAppWindow` / `Process.Responding` works from session 0 against another session's window. If not, only the heartbeat detects hangs. Answered during unit 7.
- Unit 1: shared project is a new `src/Tray/Contracts`. Say if the constant should go in an existing shared project instead (for example `WindowsSession`).
