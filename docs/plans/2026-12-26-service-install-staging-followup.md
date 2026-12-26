# Staging folder fill, stale staging and routing (follow-up to service-install-source-v2)
State: draft
Change: Review findings and user decisions: the installer removes and recreates a bad staging folder; only the installer fills staging except the tray reinstall, which copies to staging first; the admin-only folder is enough (no signature check); dev-update-stage reads only from staging. Units split; dropped stage-package (no script exists); dev-key Debug gate already exists; sms-uninstall approval gap confirmed in script-helper-install.ps1.

## Units

### Unit 1: Installer fills staging, removing any bad copy first
Status: pending
Review: model=sonnet prompt=d76cde7c016e
[high] Red test 1 needs an Administrators-owned recreated folder, which an unelevated test cannot set; test remove/recreate through an owner/ACL seam and add an elevated test asserting the filled folder passes StagingFolderTrust.Walk, including SYSTEM/Administrators-only ACL and copied-file owners. [high] A user can recreate staging between removal and creation, and directory create can accept an existing folder without applying the ACL. Create with the security descriptor, then verify owner, ACL, non-reparse and empty before copying; fail otherwise. Test with a hook between remove and create. [medium] A pre-existing folder whose owner denies Administrators can make removal fail. Take ownership and reset the ACL without following reparse points, then delete. Test with a deny ACE. [medium] No red test covers the iss wiring (fill before service-install, service-install gets the staging path, fill failure stops both). Add InstallerScriptTests; the junction test must also assert the junction is gone. QUESTION: a junction at the staging root: delete the link itself and recreate, or refuse?

The installer (elevated) removes any existing %ProgramData%\AiDevHelpersStaging, recreates it with an explicit Administrators owner, inheritance disabled and an admin-only ACL, checks it is not a reparse point before touching it, copies the package in, then runs service-install with that path. Clear-and-refill is part of this unit: each install leaves only the new package in staging. Files: installer/AiDevHelpers.iss (pass {commonappdata}\AiDevHelpersStaging), a new fill script scripts/fill-staging.ps1 with scripts/fill-staging.sha256, installer/build-installer.ps1 copy list (line 24), Host tests and InstallerScriptTests.cs. Logic lives in PowerShell functions with a base-folder seam so the tests run without elevation; the ACL step is named as an elevated test.
- [ ] Red: a pre-existing staging folder with a non-admin owner is removed and recreated with an admin owner.
- [ ] Red: a leftover file from an earlier install is gone and not in the staged copy.
- [ ] Red: a junction inside staging that points outside it is removed without touching its target; the target's files survive.
- [ ] Red: a reparse point at the staging root is refused.
- [ ] Implement; tests green; fill-staging.ps1 pinned.

### Unit 2: Tray reinstall copies to staging before it uninstalls
Status: pending
Review: model=sonnet prompt=faa043682d51
[high] The tray runs service-reinstall.ps1 from the install folder, which calls $PSScriptRoot\service-install.ps1 after service-uninstall deletes that folder. Staging the package alone does not fix it; run service-install.ps1 (with its .sha256) from staging. The ordering test must delete the source in the fake uninstall and assert install still runs. [high] The repo manifest and broker pass -SourceFolder = staging to service-reinstall, so clear-then-copy would delete its own source. Skip the fill when source equals staging (after a trust check), refuse overlapping paths, and add a red test. [high] If reinstall reuses fill-staging.ps1, the plan does not ship or pin-check it. Add fill-staging.ps1 and its .sha256 to build-package.ps1's elevated list, and verify its pin before dot-sourcing. [medium] Red test 2 is already green (Host.exe check precedes uninstall); call it a guard test and add a function seam like unit 1's, since the admin check blocks both tests. [low] ServiceActions.cs and TrayApp.cs are listed with no stated change. State the change or drop them.

service-reinstall.ps1 copies the package from its -SourceFolder into %ProgramData%\AiDevHelpersStaging inside the same elevated run, before service-uninstall deletes the install folder, then installs from staging. Fixes the deletion-order bug in the tray reinstall (its source is the install folder). Files: scripts/service-reinstall.ps1, scripts/service-reinstall.sha256 (repin), src/Tray/Tray/src/ServiceActions.cs, src/Tray/Tray/src/TrayApp.cs, src/Tray/Tray/tests/ServiceActionsTests.cs.
- [ ] Red: reinstall with the install folder as source copies to staging before the uninstall runs (ordering checked with a fake uninstall).
- [ ] Red: reinstall refuses a source without AiDevHelpers.Host.exe before it uninstalls anything.
- [ ] Implement; repin service-reinstall.sha256; tray tests green.

### Unit 3: dev-update-stage reads only from staging and validates -Version
Status: pending
Review: model=sonnet prompt=a163e39e216d
[high] The broker runs StagingFolderTrust.Walk only for service-install, service-reinstall and bootstrap-debug-install, so a user-created staging folder would feed dev-update-stage a user's key and package, elevated. Add dev-update-stage to the broker's source check or check trust in the script, with a red test for a non-admin-owned staging folder. [high] -Version "" or "." resolves to the whole updates folder and "keys" to the key folder; each is then Remove-Item'd recursively. Allow only a strict version regex in the script, and test "", ".", "..", "keys" and separators. [medium] The manifest supports only '*' globs and the exact staging-root token, so "a validated pattern" cannot be enforced there. Drop -KeyDir/-PackageDir or require the staging root exactly; validate -Version in the script; extend SourceFolderManifestTests to reject the wildcards. [medium] The admin check precedes any validation and the catch block calls Read-Host, so tests would fail for the wrong reason or hang. Put validation in testable functions and run tests with stdin closed. QUESTION: "installer only" fills staging, so nothing can place dev-private.pem, dev-public.key or a new dev package there, and every fill clears it. Should dev-update-stage be deleted, get its own elevated fill step, or keep reading from elsewhere?

scripts/dev-update-stage.ps1 takes its signing key and package only from %ProgramData%\AiDevHelpersStaging, and validates -Version so a path cannot escape the updates folder (today Join-Path $updates $Version feeds Remove-Item -Recurse -Force). Files: scripts/dev-update-stage.ps1, scripts/dev-update-stage.sha256 (repin), .aidevhelpers/elevated.json (replace the * wildcards for -KeyDir, -PackageDir and -Version with the staging token or a validated pattern).
- [ ] Red: -Version with ..\ or a rooted path is refused and deletes nothing.
- [ ] Red: -KeyDir and -PackageDir outside staging are refused.
- [ ] Implement; repin; approve-all for the repo (needs the user's yes and one UAC).

### Unit 4: Approve sms-uninstall in script-helper-install
Status: pending
Review: model=sonnet prompt=9867c2f9da4f
[low] A test for only the sms-uninstall line will not catch the next drift. Assert that every script in installer/package.elevated.json has an approve line in script-helper-install.ps1.

scripts/script-helper-install.ps1 approves service-install, service-uninstall and stop-broker, but not sms-uninstall, which installer/package.elevated.json and the repo manifest list. scripthelper verify returns 1 for an unapproved script, so setup exits 5 at line 77 when the broker answers. Add the approve line, repin scripts/script-helper-install.sha256, and add a text test.
- [ ] Red: a text test that script-helper-install.ps1 approves sms-uninstall.ps1.
- [ ] Implement; repin; tests green.

### Unit 5: Verify on an installed root
Status: pending
Review: model=sonnet prompt=9ce2fc2c5bee
[medium] scripthelper verify shows approvals only and does not exercise the staging fill or the tray reinstall. Also check staging owner/ACL, run one brokered install from staging and one tray Reinstall (with the user's yes). Treat exit 2 (no broker answer) as not verified.

Verify-only, needs the user's yes for the install. Run scripthelper verify in an elevated shell on the installed root and check every manifest script is Approved.
- [ ] With the user's yes, install from wip and run scripthelper verify; record the output.
- [ ] Record any unapproved script as a new unit.
