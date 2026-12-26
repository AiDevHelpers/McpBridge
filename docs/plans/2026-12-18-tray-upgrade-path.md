# Tray upgrade path (same as the MCP server)

> Update 2026-12-23: the code is on wip (TrayUpdateControl). Unit 5 ran: Debug 1.0.21 installed, then 1.0.22 staged and applied by the Host (497 files written, 20 removed) with the tray running again afterwards. The Always allowed tab was not looked at.

Status (2026-12-25, checked against wip): done. TrayUpdateControl and UpdateHold are on wip; Host tests pass (82). The live check ran on 2026-12-23.

## What exists

- The updater calls `UpdateHold` (`src/Tray/Host/src/TrayHold.cs`) through `McpUpdateDrain` (`src/Updates/src/UpdateDrain.cs`).
- `UpdateHold.Hold()` holds MCP.Http (stops it) and sets the tray hold (the watchdog stops relaunching the tray).
- `UpdateHold.WaitUntilStoppedAsync` waits for MCP.Http only.
- Nothing stops a running tray. The tray exe and dlls in `C:\Program Files\AiDevHelpers` stay locked, so an update cannot replace the tray.
- After `Release()`, `TrayWatchdog` relaunches the tray in each logged-on session within about 10 seconds. That part already works.

## Gap

The tray is not drained the way MCP.Http is. The fix is a tray drain that stops the tray in every logged-on session and waits for it to exit, parallel to the MCP drain.

## Decisions taken

- Stop the tray by kill, like MCP.Http. Choice from your answer "Same as MCP server".
- A kill writes no quit record, so the watchdog relaunches the tray after release. Do not use `Exit tray`, which records a quit.
- Any tool approval prompt pending in the tray when the update starts is lost and its request is denied. The release notes must say so.

## Units

1. **Failing tests (red first).** A `TrayUpdateControl` test with a fake probe and killer:
   - `Hold` stops the tray in each logged-on session and sets the tray hold.
   - `WaitUntilStoppedAsync` completes true once no tray runs in a logged-on session.
   - It completes false when a tray keeps running past the timeout.
   Record the red run (build error on the missing type is acceptable).
2. **Implement `TrayUpdateControl`** in `src/Tray/Host/src/`, taking the session list, `ITrayProbe` and `ITrayKiller`. Wrap it in `UpdateHold` so `Hold` and `WaitUntilStoppedAsync` cover the tray as well as MCP.Http. Green on the unit 1 tests.
3. **Full Host test project** green (`src/Tray/Host/tests`). Confirm `Release()` still lets the watchdog relaunch.
4. **Build and commit to local `wip`** (no push). Lite gate for the touched projects.
5. **Live check (needs you):** stage an update package, let the Host apply it, confirm the tray restarts at the new version with the Always allowed tab. The reinstall step needs an elevated shell, as before.

## Done when

- Tests in units 1 and 3 pass.
- An update applied through the Host replaces the tray and the tray is running again within about a minute, with no manual steps.
