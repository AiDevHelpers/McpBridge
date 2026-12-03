# SimpleModelServer: minimum version, upgrade, repair, installer option

Branch from `wip`; push to `wip` at the end of each unit (pull `wip` first; no PR). Parent: `docs/plans/2026-11-27-installer-and-update.md` (installer) and the Services page in `docs/plans/2026-11-27-tray-consolidated.md`.

Decided by the user (2026-12-02):
- Minimum SimpleModelServer version: 0.1.0 (the pinned release, `scripts/simple-model-server.json`).
- A missing or lower version is offered as an optional install, upgrade in place, or repair.
- Local builds use the installed SMS copy; CI pins v0.1.0.

Decided by the user (2026-12-02, answers to the review questions):
- D1. The installer does not ship SMS. It detects SMS and links to the download; no SMS installer is packed or fetched at build time.
- D2. Repair restarts the service only; no installer run.
- D3. Upgrade installs the latest GitHub release (`GetLatestAsync`, `vX.Y.Z` tags only), not the pinned version. The 0.1.0 minimum still decides Outdated.

Facts from the code:
- SMS reports its version at `http://127.0.0.1:11435/api/version` (`SimpleModelServerDownloader.RouterVersionUrl`, `ReportedVersionAsync`). A null result means missing or stopped; the service state (`ServiceStatus.Read`, `NotInstalled`) tells them apart.
- The Services page (`src/Tray/Tray/src/StatusWindow.SimpleModelServer.cs`) installs from the latest GitHub release and runs the installer with `RunInstallerAsync`.
- The installer's `[Files]` packs only `artifacts\package`; no SMS installer is packed today.
- Assumption to confirm before S2 (check on this machine, not in a later unit): the SMS installer is Inno Setup with the same AppId on each version, so a newer installer over an older install upgrades it in place. The silent switches are to be taken from the installer itself (`/?` or its `.iss` if available), not assumed.

## Units

### S1. Version status (pure logic, tray)
- New `SimpleModelServerStatus.Evaluate(string? reported, string minimum)` returning `Missing` (null), `Outdated` (below minimum), or `Current`. Trim a leading `v`; parse the `major.minor.patch` core with `System.Version`, ignoring a pre-release suffix (`0.1.0-pre` is `0.1.0`); an unparseable version is `Outdated`.
- Red first: tests for null, 0.0.9, 0.1.0, 0.1.1, `v0.1.0`, `0.1.0-pre`, and garbage.
- Localization: any new status strings go through `Strings` and the resx; run `resx_check` and `localization_sync_check`.
- Done: tests in `src/Tray/Tray/tests` pass; the Services page shows the status text for each case.

### S2. Upgrade and repair actions (tray); held on D2 and D3
- Missing: "Install" (existing, latest release). Outdated: "Upgrade" runs the latest release's installer over the install (D3). Installed but not answering while the service is Running: "Repair" restarts the service only (D2). Stopped: "Start" (existing).
- The service stop and restart around the installer run is handled by the tray, not assumed from the installer.
- Red first: a test of the action choice for each status and service state.
- Done: each button runs the installer and the status refreshes; checked live against the installed SMS (11435).

### S3. Installer detect and link (`installer/AiDevHelpers.iss`)
- No SMS component is packed. A Pascal check reads the version directly (HTTP to 11435 and the service state). When SMS is Missing or Outdated, the final page shows the status and a link to the SMS release page, and the installer does not install SMS.
- Done: a silent install shows the right status and link for Missing, Outdated and Current, checked on this machine (elevated, so UAC is needed).

### S4. Test and gate
- Lite gate on the touched projects; tray tests; `scripts/test-service-repair.ps1` unchanged; the full gate before any PR.

## Open
- D1, D2, D3 above.
- The SMS installer's silent switches and in-place upgrade behavior, confirmed before S2 and S3.
