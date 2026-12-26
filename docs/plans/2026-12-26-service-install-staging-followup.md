# Staging folder fill, stale staging and routing (follow-up to service-install-source-v2)
State: draft
Change: Review findings and user decisions: the installer removes and recreates a bad staging folder; only the installer fills staging except the tray reinstall, which copies to staging first; the admin-only folder is enough (no signature check); dev-update-stage reads only from staging. Units split; dropped stage-package (no script exists); dev-key Debug gate already exists; sms-uninstall approval gap confirmed in script-helper-install.ps1.
Change: Fold in the Sonnet review findings (commits c68cac70 to a5a284b3) and the user's answers: a junction at the staging root is removed (the link only, never its target) and the folder recreated; dev-update-stage gets its own elevated fill step (revising installer-only for dev builds); the tray reinstall installs from staging; the fill is created with its security descriptor and verified before copying; -Version is a strict pattern validated in the script; staging trust covers dev-update-stage; every manifest script is checked for an approve line; unit 5 covers a brokered install and a tray Reinstall.

## Units

### Unit 1: Installer fills staging, replacing any bad copy
Status: pending
Review: model=sonnet prompt=4684a7513555
[high] The non-elevated seam tests cannot recreate with an admin owner (a non-elevated token cannot set Administrators as owner), so verify still refuses after implementation. Make owner, SD and trusted SIDs injectable, or mark those tests elevated. The hook test plants a loose ACL or a file and asserts the specific refusal. [medium] Only a junction at the staging root is handled, not one nested in a stale folder during removal or the ownership reset (takeown /r and icacls /T can follow it). Specify a no-follow walk and add a nested-junction red test where the target survives. [medium] "Admin-only" is not precise. Specify that there are no non-admin ACEs at all, and test it without elevation through the SD builder. [medium] The test path installer/Host/tests/InstallerScriptTests.cs does not exist. Use src/Tray/Host/tests/InstallerScriptTests.cs.

The installer (elevated) prepares %ProgramData%\AiDevHelpersStaging, then copies the package in, then runs service-install with that path. Files: installer/AiDevHelpers.iss (pass {commonappdata}\AiDevHelpersStaging and call the fill first), scripts/fill-staging.ps1 with scripts/fill-staging.sha256 (new, pinned, shipped by build-package.ps1 and build-installer.ps1 copy list line 24), installer/Host/tests/InstallerScriptTests.cs. Logic lives in PowerShell functions with a base-folder seam so most tests run without elevation.
Preparation order: remove any existing staging folder (if it is a reparse point, delete only the link, never its target); create the folder with an explicit security descriptor (Administrators and SYSTEM owner, inheritance off, admin-only ACL); then verify owner, ACL, non-reparse and empty before copying. If any check fails, stop before copying.
If a user recreates the folder between removal and creation, the verify step refuses and the install stops.
- [ ] Red: a pre-existing folder with a non-admin owner is removed and recreated with an admin owner (seam test).
- [ ] Red: a leftover file from an earlier install is gone and not in the staged copy.
- [ ] Red: a junction at the staging root is deleted as a link and its target's files survive.
- [ ] Red: a folder recreated between removal and creation (hook) is refused before copying.
- [ ] Red: a deny ACE for Administrators on a pre-existing folder is removed without following reparse points (deny-ACE test).
- [ ] Red: InstallerScriptTests: fill runs before service-install; service-install gets the staging path; a fill failure stops both later steps; the junction test asserts the link is gone.
- [ ] Elevated test (named, run with the user's yes): the filled folder passes StagingFolderTrust.Walk with Administrators/SYSTEM-only ACL and admin-owned copied files.
- [ ] Implement; tests green; fill-staging.ps1 pinned.

### Unit 2: Tray reinstall installs from staging
Status: pending
Review: model=sonnet prompt=e4d18dc356d5
[medium] DependencyScanner only resolves a literal dot-source of "$PSScriptRoot\fill-staging.ps1". A Join-Path or variable form breaks approval. Specify the literal form, pin fill-staging.sha256 in .aidevhelpers/elevated.json (not in the Files list), and add a test that the staged set holds both files. [medium] "& (Join-Path $PSScriptRoot 'service-uninstall.ps1')" is not in the broker's staged set, so a brokered reinstall cannot find it. Pin service-uninstall.ps1 and its .sha256 in the manifest entry, or run it from staging after the copy. [medium] No red test that a failed fill or verify, or a staging copy missing service-install.ps1 or its .sha256, stops before uninstall. Add both. [medium] "After the trust check" for source equal to staging is undefined. Name a separate walk (owner, ACL, reparse, all entries) and add an untrusted-staging refusal test. Unit 1's verify requires an empty folder, so it cannot be reused here.

scripts/service-reinstall.ps1 copies the package from its -SourceFolder into staging inside its elevated run, then uninstalls, then runs service-install.ps1 from staging with its .sha256 pin checked, so the install no longer depends on the install folder that uninstall deletes. When -SourceFolder already equals staging, the copy is skipped after the trust check; overlapping paths are refused. The fill-staging.ps1 dot-source checks its pin first.
Files: scripts/service-reinstall.ps1, scripts/service-reinstall.sha256 (repin), scripts/build-package.ps1 (elevated list: add fill-staging.ps1 and its .sha256), installer/package.elevated.json pins if needed, src/Tray/Tray/tests/ServiceActionsTests.cs. No change to src/Tray/Tray/src/ServiceActions.cs or TrayApp.cs: they already pass the package folder.
- [ ] Red: reinstall with the install folder as source copies to staging before uninstall; the fake uninstall deletes the source and install still runs from staging.
- [ ] Red: source equal to staging skips the copy and does not delete its own source.
- [ ] Red: overlapping source and staging paths are refused before any uninstall.
- [ ] Guard (already green): reinstall refuses a source without AiDevHelpers.Host.exe before uninstalling; add a function seam so the admin check does not block the test.
- [ ] Red: build-package.ps1 lists fill-staging.ps1 and its .sha256 as elevated.
- [ ] Implement; repin; tray tests green.

### Unit 3: dev-update-stage: own elevated fill, strict -Version, trusted staging
Status: pending
Review: model=sonnet prompt=8266e0124746
[high] Keys share the staging root with the package, and -PackageDir must be that root. Copy-Item $PackageDir puts dev-private.pem into updates\<Version>, which Users can read (UpdatesFolderAcl.cs). A later install or repair from staging copies it into Program Files, also readable by Users. Keep keys outside the package root, or exclude them in every consumer. Add a red test that no dev-private.pem reaches updates\<Version> or an install target. (Open question to the user.) [high] fill-dev-staging copies a user-writable package into the admin-trusted staging folder, and the plan does not say who may run it or with what args. If brokered through elevated.json with a wildcard, an approved run could launder a package into a LocalSystem install. State how it is invoked, and test that the manifests cannot pass it a wildcard. (Open question to the user.) [high] dev-update-stage.ps1 throws at the admin check before reaching any argument, so a non-elevated "bad -Version is refused, deletes nothing" test is already green. Test the validation function directly, or validate before the admin check, and assert the specific message. Add a valid-value control. [medium] InstallSourceRefusal (RequestHandler.cs) assumes one flag and args.Count == 2, so adding dev-update-stage to InstallSourceFlag refuses every run. Give it its own six-argument branch and extend the Walk condition. Test that an admin-owned staging runs, and assert the staging reason in the refusal test. [low] The $ in the -Version regex accepts a trailing newline, and the prerelease class rejects "-pr-12". Use \z, and allow - if such versions are used.

Dev inputs get their own elevated fill step (scripts/fill-dev-staging.ps1, pinned, shipped) that copies dev-private.pem, dev-public.key and a chosen dev package into staging, using the same preparation and verify steps as unit 1. dev-update-stage.ps1 then reads its key and package only from staging. The broker's source check covers dev-update-stage too, so a non-admin-owned staging folder is refused.
-Version must match a strict regex in the script (for example ^\d+\.\d+\.\d+(-[A-Za-z0-9.]+)?$), so "", ".", "..", "keys" and any separator are refused before anything is removed. Validation lives in testable functions. The manifest supports only * and the exact staging token, so -KeyDir and -PackageDir are required to be the staging root exactly (no subfolders), and SourceFolderManifestTests rejects wildcards on these arguments.
Files: scripts/dev-update-stage.ps1 and .sha256 (repin), scripts/fill-dev-staging.ps1 and .sha256 (new), scripts/build-package.ps1, .aidevhelpers/elevated.json, src/ScriptHelper/src/RequestHandler.cs (trust check for dev-update-stage), src/ScriptHelper/tests/ManifestLocationTests.cs.
- [ ] Red: -Version of "", ".", "..", "keys", a rooted path, and a path with a separator is refused and deletes nothing (runs with stdin closed).
- [ ] Red: -KeyDir and -PackageDir other than the staging root are refused.
- [ ] Red: the broker refuses dev-update-stage when staging is not admin-owned.
- [ ] Red: SourceFolderManifestTests rejects wildcards on the dev-update-stage arguments.
- [ ] Implement; repin; approve-all for the worktree (needs the user's yes and one UAC).

### Unit 4: Approve sms-uninstall; every manifest script approved
Status: pending
Review: model=sonnet prompt=e8c76cc7d094
[low] The test should match the approve $Target '<name>' invocation, not only the file name. Coverage of package.elevated.json is right.

scripts/script-helper-install.ps1 approves service-install, service-uninstall and stop-broker, but not sms-uninstall, which installer/package.elevated.json and the repo manifest list. verify returns 1 for an unapproved script, so setup exits 5 at line 77 when the broker answers.
Add the approve line, repin scripts/script-helper-install.sha256, and add a test that every script in installer/package.elevated.json has an approve line in script-helper-install.ps1 (not only sms-uninstall).
- [ ] Red: text test that every installer/package.elevated.json script has an approve line.
- [ ] Implement; repin; tests green.

### Unit 5: Verify on an installed root
Status: pending
Review: model=sonnet prompt=82ba0b35d131
[medium] scripthelper verify does not check staging owner or ACL (AllowlistVerifier never calls StagingFolderTrust). Add an explicit Get-Acl or walk step and record its result. Exit 2 handling is correct and claims no verification.

Needs the user's yes for the install. Run from wip, not the worktree branch.
- [ ] scripthelper verify on the installed root: every manifest script Approved, staging owner and ACL admin-only.
- [ ] One brokered install from staging, and one tray Reinstall, with the user's yes; record each result.
- [ ] Treat exit 2 (no broker answer) as not verified, and say so.
- [ ] Record any unapproved script or failed step as a new unit.
