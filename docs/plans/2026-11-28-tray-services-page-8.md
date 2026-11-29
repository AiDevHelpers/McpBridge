# Services page (unit 8)

Parent plan: `docs/plans/2026-11-27-tray-consolidated.md` (unit 8). Depends on unit 3 (service scripts, done), unit 5 (MVVM shell, PR #125) and the elevation client (`elev`). Update buttons come after unit 10b and are not in this plan.

## Scope

The page shows the AiDevHelpers service state and the extension install state, and offers:

- Service: install, reinstall, uninstall, start, stop, restart, startup type (automatic or manual). Install, reinstall, uninstall and startup type are elevated. Start, stop and restart go through `sc.exe` under the elevated runner when needed.
- VS and VS Code extension install, through `scripts/update-vs-extension.ps1` (one installer run, all Visual Studio instances closed) and the VS Code equivalent.
- Run-at-login toggle: the HKCU Run value `AiDevHelpers` points at the installed tray exe. No elevation.

## Decisions

- Pure logic (what is allowed in each state, what command runs, what the registry value should be) lives in the tray project as testable classes. The UI only binds to it.
- Elevated work goes through the existing `elev` client. The tray never runs a script itself and never asks for admin rights directly.
- The extension install refuses while any Visual Studio or VS Code process runs, and says which one.

## Units (each: failing test first, red run recorded, then the code)

### Unit 8.1: Service action rules
- `ServiceActionRules.Allowed(ServiceState state, bool installed)`: returns the set of enabled actions. Install only when not installed; reinstall, uninstall, start, stop, restart only when installed; start only when stopped, stop and restart only when running.
- Tests (`src/Tray/Tray/tests/ServiceActionRulesTests.cs`): `InstallOnlyWhenNotInstalled`, `StartOnlyWhenStopped`, `StopAndRestartOnlyWhenRunning`, `TransitioningAllowsNothing`.

### Unit 8.2: Run-at-login
- `RunAtLogin` with an injected `IRunKey` (get, set, delete string value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`). The real implementation uses `Microsoft.Win32.Registry.CurrentUser`.
- Value written: `"<installed tray exe>"` quoted, read from the installed path. Enable writes it, disable deletes it.
- Tests (`src/Tray/Tray/tests/RunAtLoginTests.cs`, fake key): `EnableWritesQuotedTrayPath`, `DisableRemovesValue`, `StateReflectsValue`, `DisableWhenAbsentIsNoOp`.

### Unit 8.3: Elevated service actions
- `ServiceActions` builds the elev command for each action: install (`service-install.ps1 -SourceFolder`), uninstall (`service-uninstall.ps1`), start, stop, restart and startup type (`sc.exe`, elevated). It runs through an injected `IElevatedRunner` and returns the exit code and message.
- Install's source folder is the tray's own package folder (the `artifacts\package` layout, passed in).
- Tests (`src/Tray/Tray/tests/ServiceActionsTests.cs`, fake runner): `InstallPassesSourceFolder`, `UninstallRunsUninstallScript`, `StartupTypeSetsAutomaticOrManual`, `NonZeroExitIsReported`, `ActionRefusedWhenRuleForbidsIt`.

### Unit 8.4: Extension install
- `ExtensionInstall.Plan(IProcessList)`: refuses with the names of running Visual Studio (`devenv`) or VS Code (`Code`) processes; otherwise returns the install command for `update-vs-extension.ps1` (VS) or the VS Code script.
- Tests (`src/Tray/Tray/tests/ExtensionInstallTests.cs`): `RefusesWhileVisualStudioRuns`, `RefusesWhileVsCodeRuns`, `PlansInstallWhenNothingRuns`.

### Unit 8.5: Page and view model
- `ServicesViewModel` (MVVM, as unit 5): exposes the state, the enabled actions from 8.1, the run-at-login flag, and commands that call 8.2 to 8.4. Busy state while an action runs; failures shown in the page's status line.
- `ServicesPage.xaml` added to the shell navigation. Strings go in `Strings.resx` (XAML localization test must pass).
- Tests (`src/Tray/Tray/tests/ServicesViewModelTests.cs`): `CommandsDisabledWhileBusy`, `FailureShowsInStatusLine`, `RunAtLoginToggleUpdatesRegistry`.

### Unit 8.6: Verification
- Lite gate on `src/Tray/Tray`.
- Manual (the user): open the page, check each action's state, run the elevated actions with UAC. Recorded in the plan as "not verified" until then.

## Decisions (answered 2026-11-28)

- **Start, stop, restart, startup type:** no `elev` route exists (elev runs only allowlisted scripts). Chosen: grant the installing user's SID start, stop and change-config rights on the service. The tray then calls `ServiceController` without UAC. `service-install.ps1` gains that `sc sdset` step, so it needs a new pin and `-WritePin`. The grantee is the installing user only, not Authenticated Users. Re-install is needed if the user changes.
- **Script source:** ship the install and extension scripts, their pins, `.elevated.json` and a prebuilt VSIX in the package. The tray runs from `%ProgramFiles%\AiDevHelpers`, so the scripts must sit there too.
- **Reinstall:** dropped. Offer uninstall and install only.

## Review findings folded in (Sonnet, 2026-11-28)

- `elev` cannot run `sc.exe`: resolved by the ACL grant above, not by `elev`.
- Install and uninstall stop the tray (`28979cc`), so the tray cannot show their exit codes. Show the result from `status.json` on the next start, and have the tray relaunch itself after install.
- VS Code: no refusal while `Code` runs. The VS Code script says "reload its window". Refuse only while `devenv` runs (the VS script checks this itself; keep it as the real gate).
- The extension scripts run directly with `pwsh -File` (not `elev`). Both need `#Requires -Version 7`. The busy state needs a cancel or timeout.
- Run key: the value is `"%ProgramFiles%\AiDevHelpers\AiDevHelpers.Tray.exe"`, not `Environment.ProcessPath`. A stale or different value is not "on". Uninstall must also remove the Run value (`docs/plans/archived/2026-11-26-tray-service.md:94`), which `service-uninstall.ps1` does not do yet.
- Unit 8.1 uses `Allowed(ServiceState)`; `NotInstalled` is already a state. Startup type is allowed when installed, in any state.
- Navigation: the unit 5 shell is a `StatusWindow` with a `TabControl`. `ServicesPage` is a new `TabItem`. Name the run-at-login toggle so it does not clash with the existing `StartupBox`.
- Checks: pin and `-WritePin` for each changed elevated script; the lite gate, including `resx_check`, `string_scan` and `localization_sync_check`; `XamlLocalizationTests` covers only `Text`, `Content`, `Title` and `Header`, so set `ToolTip` and similar from code-behind.

## Status
- Plan written 2026-11-28. Review: done, findings folded in.
- Unit 8.1: done. Red: `ServiceActionRulesTests` failed to compile. Green: Tray 69/69.
- Unit 8.2: done. Red was not recorded separately: the tests and `RunAtLogin.cs` were written in one batch. Green: RunAtLoginTests 5/5; Tray 74/74.
- Unit 8.3 (part): `service-install.ps1` grants the installing user's SID start, stop, config and query rights via `sc sdset`, and is re-pinned. Not verified: the grant needs an elevated install on a real machine (user's UAC). The SDDL splice was checked only on a service with no SACL; the `S:(` branch is untested.
- Unit 8.3 (service actions): done. Red: `ServiceActionsTests` failed to compile. Green: start, stop, restart and startup type through `WindowsServiceControl`; install and uninstall through `IElevatedRunner`. Install and uninstall run through `ElevClientRunner` (`elev.exe run <package folder> scripts/service-install.ps1 -SourceFolder ...`), decided 2026-11-29 ("Use elev client"). The package now ships `elev.exe` and `.elevated.json` (`installer/package.elevated.json`, copied by `scripts/build-installer.ps1`). The installer now runs `scripts/script-helper-install.ps1` (pinned, elevated) after the service step: `elev register` of the install folder, broker copied to `%ProgramData%\AiDevHelpers\script-helper\bin`, `elev approve --approved-in-chat` for both service scripts, `elev verify`. Not verified on a real elevated install; on a machine without a TPM the registration refuses (no `--allow-no-tpm`). The install script stops the tray, so the tray cannot show its exit code (plan item: show the result from `status.json` on next start).
- Unit 8.4 (extension install): done as logic only. Red: `ExtensionInstallTests` failed to compile. Decision change: VS Code is not refused while running (the script says reload). The page does not run the scripts yet; the scripts are not shipped in the package.
- Unit 8.5 (page): done. `ServicesViewModel` tests: `CommandsDisabledWhileBusy`, `FailureShowsInStatusLine`, `RunAtLoginToggleUpdatesRegistry`. `ServicesTab` added to `StatusWindow`. Gap: the page's status text uses the English messages from `ServiceActions`, not `Strings.resx`. Only the labels are in resx.
- Unit 8.6: lite gate partly run: Tray build clean, Tray tests 93/94 (1 skipped, #135), `dotnet format` analyzers 0 findings. `resx_check` and `localization_sync_check` not run. Manual UI check not done (the user).
- Not done: run-at-login is not yet on the page's tab as a separate item (it is a checkbox); the 8.3 install-script grant is untested on a real machine.

## Follow-up (2026-11-29, branch `feat/tray-unit8-followups`)

- Uninstall: new `elev unregister <root>` verb (`ProjectRegistry.Unregister`, tests `Unregister_*`, `Unregister_CallsTheSetupAndExitsZero`; ScriptHelper 497 green). `service-uninstall.ps1` runs it before deleting the folder, removes the HKCU Run value for its own identity, and tolerates a locked `elev.exe` (the elev client runs from that folder) by reporting the leftover files. The tray removes its own Run value before it starts the uninstall. The installer's Run entry has `uninsdeletevalue`. The shared broker under `%ProgramData%` stays on purpose. Red runs were not recorded separately (tests and code written in one batch). Not verified on a real elevated machine.
- Bug found: the tray asked elev for `scripts/service-install.ps1`, but the package and `installer/package.elevated.json` list `service-install.ps1`. Fixed with `PackageScripts` and a test that checks the names against the manifest.
- Result after the tray stops: both scripts write `%ProgramData%\AiDevHelpers\tray\last-action.json`; the next tray start shows it once (`LastActionResult`, tests). After install the watchdog relaunches the tray (read from code, not run). Both scripts re-pinned.
- Localization: status-line messages moved to `Strings.resx`; `resx_check` shows no missing keys, `localization_sync_check` no findings (there are no culture files).
- Extension install (8.4): `install-vs-extension.ps1` and `install-vscode-extension.ps1` (packaged, not elevated, no pin) run by the page with `pwsh -File`; `build-installer.ps1` builds both VSIX files into `extensions\`. Tray tests 116 green, solution builds. Not run: the VSIX build in `build-installer.ps1`, the install scripts against a real VS or VS Code, the UI.
- Still the user's: manual UI check, elevated install and uninstall with UAC.
