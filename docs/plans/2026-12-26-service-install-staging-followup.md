# Staging folder fill, stale staging and routing (follow-up to service-install-source-v2)
State: draft

## Units

### Unit 1: Installer fills the staging folder
Status: pending

The installer (already elevated) creates %ProgramData%\AiDevHelpersStaging with the admin-only ACL and copies the package in, then runs service-install with the token. Files: installer scripts and the install script path; no change to the broker rule.
- [ ] Red: an installer-run install copies the package into a folder whose owner and ACL pass StagingFolderTrust.Walk.
- [ ] Red: the installer refuses to run when the folder exists with a non-admin owner.
- [ ] Implement; tests green.

### Unit 2: Stale staging is cleared and refilled
Status: pending

Each install deletes the staging folder's contents and copies the new package in, so nothing from an earlier install runs.
- [ ] Red: a leftover file from an earlier install is gone after a new install and is not in the staged package.
- [ ] Red: the clear step never touches anything outside the staging folder.
- [ ] Implement; tests green.

### Unit 3: Dev key accepted in Debug builds only
Status: pending

Keep packages signed with the dev key accepted only by Debug builds. Release builds accept only CI-signed packages.
- [ ] Red: a Release host refuses a dev-key-signed package.
- [ ] Red: a Debug host still accepts one.
- [ ] Implement; tests green.

### Unit 4: Routing, uninstall, dev-update-stage and sms-uninstall
Status: pending

Route tray reinstall, stage-package and the uninstall path through the staging folder. Restrict scripts/dev-update-stage.ps1 (its -KeyDir, -PackageDir and -Version wildcards). Resolve the sms-uninstall.ps1 approval gap that scripthelper verify showed.
- [ ] Red tests for each route and for the dev-update-stage manifest.
- [ ] Implement; tests green.
- [ ] Verify with scripthelper verify on an installed root (needs the user's yes for the install).
