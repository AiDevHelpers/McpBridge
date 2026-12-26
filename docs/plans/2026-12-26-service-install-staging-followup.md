# Staging folder fill, stale staging and routing (follow-up to service-install-source-v2)
State: draft
Change: Review findings and user decisions: the installer removes and recreates a bad staging folder; only the installer fills staging except the tray reinstall, which copies to staging first; the admin-only folder is enough (no signature check); dev-update-stage reads only from staging. Units split; dropped stage-package (no script exists); dev-key Debug gate already exists; sms-uninstall approval gap confirmed in script-helper-install.ps1.
Change: Fold in the Sonnet review findings (commits c68cac70 to a5a284b3) and the user's answers: a junction at the staging root is removed (the link only, never its target) and the folder recreated; dev-update-stage gets its own elevated fill step (revising installer-only for dev builds); the tray reinstall installs from staging; the fill is created with its security descriptor and verified before copying; -Version is a strict pattern validated in the script; staging trust covers dev-update-stage; every manifest script is checked for an approve line; unit 5 covers a brokered install and a tray Reinstall.
Change: Fold in the second re-review (commits 068c8776 to f5df6dea) and the user's answers: dev keys go in a separate admin-only folder (%ProgramData%\AiDevHelpersDevKeys, its own trust check and manifest token), never in staging; fill-dev-staging runs only through a direct UAC prompt each time, never through the broker or a manifest wildcard. Other findings: injectable owner/ACL/trusted-SID seams, no-follow walks, literal dot-source and pins, an explicit staging walk for verify, InstallSourceRefusal six-argument branch, validation before the admin check, and the correct test path src/Tray/Host/tests/InstallerScriptTests.cs.
Change: Split: dev-update-stage (old unit 3) moves to 2026-12-26-dev-update-stage-staging. Applied the two answers: the install side never handles dev-private.pem, and install refuses older staged versions (new unit 3). Fold in the review findings for units 1, 2, 4, 5: no-follow removal with top-down ownership before enumerating; service-install.ps1 called from staging via Join-Path after uninstall; all four scripts pinned because DependencyScanner does not scan & calls; a PowerShell-driven test file with a seam; a dot-source-free functions file pinned before loading; the build-installer path is scripts/build-installer.ps1; verify runs its staging walk elevated through a pinned script.

## Units

### Unit 1: Installer fills staging, replacing any bad copy
Status: pending

The installer (elevated) prepares %ProgramData%\AiDevHelpersStaging, copies the package in, then runs service-install with that path. Files: installer/AiDevHelpers.iss (pass {commonappdata}\AiDevHelpersStaging, call the fill first), scripts/fill-staging.ps1 with scripts/fill-staging.sha256 (new, shipped by scripts/build-package.ps1 and the copy list in scripts/build-installer.ps1), src/Tray/Host/tests/InstallerScriptTests.cs. The prepare and verify functions live in a functions file, scripts/staging-functions.ps1 with its .sha256, which the fill checks before loading. Injectable seams for owner, security descriptor and trusted SIDs let most tests run without elevation.
Preparation: walk the existing folder top-down. Take ownership and set an admin-only DACL on each directory before enumerating it, so a user cannot swap a subfolder for a junction mid-walk. Remove reparse points as links, never following them, including nested ones. Create the folder with an explicit security descriptor with no non-admin ACEs (Administrators and SYSTEM only, inheritance off). Verify owner, ACL, non-reparse and empty before copying. Any failed check stops before copying.
- [ ] Red (seam, no elevation): a pre-existing folder with a non-admin owner is recreated with the admin owner in the descriptor.
- [ ] Red (seam, no elevation): the SD builder produces no non-admin ACE.
- [ ] Red: a leftover file from an earlier install is gone and not in the staged copy.
- [ ] Red: a junction at the staging root is deleted as a link and its target's files survive.
- [ ] Red: a junction nested in a stale folder is deleted as a link and its target survives.
- [ ] Red: a user swaps a subfolder for a junction during the walk; the delete does not leave the tree behind.
- [ ] Red: a deny ACE for Administrators on a pre-existing folder is cleared before deletion.
- [ ] Red (hook): a loose ACL or a file planted after removal is refused before copying.
- [ ] Red: InstallerScriptTests: fill runs before service-install; service-install gets the staging path; a fill failure stops both later steps.
- [ ] Named elevated test (run with the user's yes): the filled folder passes StagingFolderTrust.Walk with Administrators and SYSTEM only.
- [ ] Implement; tests green; pins for fill-staging and staging-functions.

### Unit 2: Tray reinstall installs from staging
Status: pending

scripts/service-reinstall.ps1 copies the package from its -SourceFolder into staging inside its elevated run, then uninstalls, then runs service-install.ps1 from staging. After uninstall the install folder is gone, so the install must be called as Join-Path <staging> 'service-install.ps1', not via $PSScriptRoot (scripts/service-reinstall.ps1:28-30 has the bug today). Uninstall is also called from a path that is pinned (see below).
DependencyScanner (src/ScriptHelper/src/DependencyScanner.cs) scans only dot-source and Import-Module, not & calls. So staging-functions.ps1, fill-staging.ps1, service-uninstall.ps1 and service-install.ps1 are all pinned explicitly, each with its .sha256. The current repo entry in .aidevhelpers/elevated.json lacks service-install.sha256, and that is added. Dot-sourcing is limited to the functions file, which has no param() and no main body, so it cannot overwrite reinstall's $SourceFolder.
When -SourceFolder equals staging, the copy is skipped only after a separate staging walk (owner, ACL, reparse, all entries), which refuses an untrusted folder. Overlapping source and staging paths are refused before any uninstall. A failed fill or verify, or a staged copy missing service-install.ps1 or its .sha256, stops before uninstall.
Files: scripts/service-reinstall.ps1 and .sha256 (repin), scripts/staging-functions.ps1 (new, pinned), scripts/build-package.ps1 (elevated list), .aidevhelpers/elevated.json (pins for the four files), installer/package.elevated.json pins if needed, and a PowerShell-driven test file under src/ScriptHelper/tests (not ServiceActionsTests.cs, which tests C# and cannot test script ordering). ServiceActions.cs and TrayApp.cs are not changed.
- [ ] Red: reinstall from an install-folder source copies to staging before uninstall; the fake uninstall deletes the script folder and install still runs from staging.
- [ ] Red: source equal to staging skips the copy only after the staging walk, and does not delete its own source.
- [ ] Red: source equal to staging with an untrusted staging folder is refused before any uninstall.
- [ ] Red: overlapping source and staging paths are refused before any uninstall.
- [ ] Red: a failed fill or verify stops before uninstall.
- [ ] Red: a staged copy missing service-install.ps1 or its .sha256 stops before uninstall.
- [ ] Red: the staged set holds all four pinned files and the pins match.
- [ ] Guard (already green): reinstall refuses a source without AiDevHelpers.Host.exe before uninstalling; the seam keeps the admin check from blocking it.
- [ ] Implement; repin; tray tests green.

### Unit 3: Refuse older staged versions
Status: pending

service-install.ps1 reads the version of the staged package and of the installed service, and refuses a staged package older than the installed one. Equal versions are allowed. Dev-build overrides are decided in the dev-update-stage plan, not here.
- [ ] Red: a staged package older than the installed one is refused before uninstall.
- [ ] Red: an equal version proceeds.
- [ ] Implement; repin service-install.sha256; tests green.

### Unit 4: Approve sms-uninstall; every manifest script approved
Status: pending

scripts/script-helper-install.ps1 approves service-install, service-uninstall and stop-broker, but not sms-uninstall, which installer/package.elevated.json and the repo manifest list. verify returns 1 for an unapproved script, so setup exits 5 at line 77 when the broker answers.
Add the approve line with the literal invocation "approve $Target 'sms-uninstall.ps1'", repin scripts/script-helper-install.sha256, and add a test that every script in installer/package.elevated.json has an approve line matching that invocation form, not only the file name.
- [ ] Red: text test that every installer/package.elevated.json script has an approve invocation.
- [ ] Implement; repin; tests green.

### Unit 5: Verify on an installed root
Status: pending

Needs the user's yes for the install. Run from wip, not the worktree branch.
- [ ] scripthelper verify on the installed root: every manifest script Approved.
- [ ] Staging and key-root check: run a walk (owner, ACL, reparse, all entries) through a pinned script, elevated. scripthelper verify does not check staging, and staging has no non-admin ACEs, so a non-elevated Get-Acl is denied.
- [ ] One brokered install from staging, and one tray Reinstall, with the user's yes; record each result.
- [ ] Treat exit 2 (no broker answer) as not verified, and say so.
- [ ] Record any unapproved script or failed step as a new unit.
