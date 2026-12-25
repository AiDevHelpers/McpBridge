# SimpleModelServer: minimum version, upgrade, repair, installer option

Branch from `wip`; push to `wip` at the end of each unit (pull `wip` first; no PR). Parent: `docs/plans/2026-11-27-installer-and-update.md` (installer) and the Services page in `docs/plans/2026-11-27-tray-consolidated.md`.

Status (2026-12-06, audited against wip): IN_PROGRESS. S1 done; S2 and S3 done in code (`cbad948`, `ceb10a5`, `8686729`) ; on 2026-12-24 the installed server was running and current. Open: Repair/Upgrade buttons and post-install notice at the tray; S4 full gate. See Open.

Decided by the user (2026-12-02):
- Minimum SimpleModelServer version: 0.1.0 (the pinned release, `scripts/simple-model-server.json`).
- A missing or lower version is offered as an optional install, upgrade in place, or repair.
- Local builds use the installed SMS copy; CI pins v0.1.0.
- D1. The installer does not ship SMS. It detects SMS and links to the download; no SMS installer is packed or fetched at build time.
  - Changed by the user, 2026-12-07: SMS is a component on the installer's Select Components page. When SMS is installed and current it is listed checked and grayed out; otherwise it is included by default. Setup downloads the pinned release (`scripts/simple-model-server.json`, SHA-256 checked) and runs it with `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`. Still not packed in the installer or fetched at build time. The bar is 40% file copy, then 20% each for SMS, Visual Studio and VS Code.
- D2. Repair restarts the service only; no installer run.
- D3. Upgrade installs the latest GitHub release (`GetLatestAsync`, `vX.Y.Z` tags only), not the pinned version. The 0.1.0 minimum still decides Outdated.

Facts from the code:
- SMS reports its version at `http://127.0.0.1:11435/api/version` (`SimpleModelServerDownloader.RouterVersionUrl`, `ReportedVersionAsync`). A null result means missing or stopped; the service state (`ServiceStatus.Read`, `NotInstalled`) tells them apart.
- The installer's `[Files]` packs only `artifacts\package`; no SMS installer is packed (D1).
- Assumption not yet confirmed on this machine: the SMS installer is Inno Setup with the same AppId on each version, so a newer installer over an older install upgrades it in place. Silent switches and in-place behavior to be checked from the installer itself before the live check of Upgrade.

## Units

### S1. Version status (pure logic, tray): done
- `SimpleModelServerStatus.Evaluate(string? reported, string minimum)` returns `Missing` (null), `Outdated` (below minimum or unreadable), or `Current`. A leading `v` and a pre-release suffix are ignored. `MinimumVersion = "0.1.0"`.
- Red run recorded; tests in `src/Tray/Tray/tests/SimpleModelServerStatusTests.cs`.
- Commit: `1a185b8`, merged to `wip` as `cbad948`.
- Not done under S1: the status text per case is shown on the Services page only through S2's button wiring, not as a separate status line.

### S2. Upgrade and repair actions (tray): done in code, live check pending
- `SimpleModelServerActions.Choose(state, service)`: Install (not installed), Upgrade (Outdated), Repair (installed, Running, not answering), Start (Stopped), None (Current and Running, or Transitioning).
- The Services page: the SMS button shows Install, Upgrade or Repair; Upgrade and Install run the latest release's installer; Repair restarts the service; Start uses the existing Start button.
- Labels added to `Strings.resx` (`SmsUpgrade`, `SmsRepair`).
- Red run recorded; tests in `src/Tray/Tray/tests/SimpleModelServerActionsTests.cs`; 168 tray tests pass.
- Commit: `ceb10a5` on `wip`.
- Open: the live check on the Services page (needs the new tray build installed, which needs UAC).

### S3. Installer detect and link: done in code, live check pending
- `installer/AiDevHelpers.iss`: after install, `ShowSmsNotice` reads the version on port 11435 (WinHttp) and the service state (`sc query`). When SMS is missing or older than 0.1.0 it shows a message box with the release page link.
- Deviation from the first plan: the notice is a message box after install, not a line on the final wizard page.
- Verified: the script compiles with Inno Setup 6 (existing PrivilegesRequired/HKCU warning only).
- Commit: `8686729` on `wip`.
- Open: the live check (a silent install needs elevation).

### S4. Test and gate: partly done
- Done: tray tests (168 pass, 1 skipped), Host tests (55 pass), lite gate checks: lint 0, localization sync 0, string scan 0. `resx_check` lists `SmsUpgrade` and `SmsRepair` as unused because they are used through a switch expression the check cannot see.
- Open: the full gate before any PR (no PR planned yet; the plan pushes to `wip` per unit).

## Open
- Live check of the Services page buttons (S2) on the installed build.
- Live check of the post-install notice (S3), with an elevated install.
- Confirm the SMS installer's silent switches and in-place upgrade behavior (see Facts).
- Full gate before any PR to `dev` or `main`.

## Live checks, 2026-12-24

SimpleModelServer 1.0.0 is running and current. Open: the Services page Repair/Upgrade buttons and the post-install notice need a person at the tray.
