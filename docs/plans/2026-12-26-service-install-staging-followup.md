# Staging folder fill, stale staging and routing (follow-up to service-install-source-v2)
State: draft
Change: Review findings and user decisions: the installer removes and recreates a bad staging folder; only the installer fills staging except the tray reinstall, which copies to staging first; the admin-only folder is enough (no signature check); dev-update-stage reads only from staging. Units split; dropped stage-package (no script exists); dev-key Debug gate already exists; sms-uninstall approval gap confirmed in script-helper-install.ps1.
Change: Fold in the Sonnet review findings (commits c68cac70 to a5a284b3) and the user's answers: a junction at the staging root is removed (the link only, never its target) and the folder recreated; dev-update-stage gets its own elevated fill step (revising installer-only for dev builds); the tray reinstall installs from staging; the fill is created with its security descriptor and verified before copying; -Version is a strict pattern validated in the script; staging trust covers dev-update-stage; every manifest script is checked for an approve line; unit 5 covers a brokered install and a tray Reinstall.
Change: Fold in the second re-review (commits 068c8776 to f5df6dea) and the user's answers: dev keys go in a separate admin-only folder (%ProgramData%\AiDevHelpersDevKeys, its own trust check and manifest token), never in staging; fill-dev-staging runs only through a direct UAC prompt each time, never through the broker or a manifest wildcard. Other findings: injectable owner/ACL/trusted-SID seams, no-follow walks, literal dot-source and pins, an explicit staging walk for verify, InstallSourceRefusal six-argument branch, validation before the admin check, and the correct test path src/Tray/Host/tests/InstallerScriptTests.cs.

## Units

### Unit 1: Installer fills staging, replacing any bad copy
Status: pending
Review: model=sonnet prompt=b579388b1b00
[medium] The no-follow removal of a user-owned stale folder is check-then-recurse. A user can swap a subfolder for a junction mid-walk and make the elevated delete leave the tree. Take ownership and set an admin-only DACL on each directory top-down before enumerating it (also needed for the deny-ACE case). [low] The copy list is scripts/build-installer.ps1, not installer/build-installer.ps1, which does not exist.

The installer (elevated) prepares %ProgramData%\AiDevHelpersStaging, copies the package in, then runs service-install with that path. Files: installer/AiDevHelpers.iss (pass {commonappdata}\AiDevHelpersStaging, call the fill first), scripts/fill-staging.ps1 with scripts/fill-staging.sha256 (new, shipped by scripts/build-package.ps1 and the installer/build-installer.ps1 copy list), src/Tray/Host/tests/InstallerScriptTests.cs. Logic lives in PowerShell functions with injectable seams for the owner, the security descriptor and the trusted SIDs, so most tests run without elevation.
Preparation: remove any existing staging folder with a no-follow walk (a reparse point is deleted as a link, never followed, including nested links inside a stale folder); create the folder with an explicit security descriptor that has no non-admin ACEs at all (Administrators and SYSTEM only, inheritance off); then verify owner, ACL, non-reparse and empty before copying. Any failed check stops before copying.
- [ ] Red (seam, no elevation): a pre-existing folder with a non-admin owner is removed and recreated with the admin owner in the descriptor.
- [ ] Red (seam, no elevation): the SD builder produces no non-admin ACE.
- [ ] Red: a leftover file from an earlier install is gone and not in the staged copy.
- [ ] Red: a junction at the staging root is deleted as a link and its target's files survive.
- [ ] Red: a junction nested in a stale staging folder is deleted as a link and its target survives.
- [ ] Red: a deny ACE for Administrators on a pre-existing folder is removed without following reparse points.
- [ ] Red (hook): the test plants a loose ACL or a file after removal and asserts the specific refusal before copying.
- [ ] Red: InstallerScriptTests: fill runs before service-install; service-install gets the staging path; a fill failure stops both later steps.
- [ ] Named elevated test (run with the user's yes): the filled folder passes StagingFolderTrust.Walk with Administrators and SYSTEM only.
- [ ] Implement; tests green; fill-staging.ps1 pinned.

### Unit 2: Tray reinstall installs from staging
Status: pending
Review: model=sonnet prompt=4a1e7ba1eb71
[high] The plan says run service-install.ps1 from staging but requires the call & "$PSScriptRoot\service-install.ps1". In a tray reinstall $PSScriptRoot is the install folder, which uninstall deletes, so the call fails and the service stays removed (scripts/service-reinstall.ps1:28-30). Call Join-Path staging 'service-install.ps1' after uninstall; the red test's fake uninstall must delete the script folder too. [high] DependencyScanner scans only dot-source and Import-Module, never & calls (src/ScriptHelper/src/DependencyScanner.cs:18-44). The & form stages nothing, so the pin list leaves service-uninstall.ps1 and service-install.ps1 out of the brokered stage. Pin all four files, including service-install.sha256 (missing from .aidevhelpers/elevated.json:10), and fix the DependencyScanner red. [medium] The listed test file ServiceActionsTests.cs tests C# with ServiceActions.cs unchanged, so it cannot test script ordering. Name a PowerShell-driven test file and a function/injection seam. [medium] Dot-sourcing a fill-staging.ps1 with param() and a main body runs it, and its -SourceFolder overwrites reinstall's $SourceFolder. Require a dot-source guard with no clobbering params, or a separate functions file pinned and hash-checked before loading.

scripts/service-reinstall.ps1 copies the package from its -SourceFolder into staging inside its elevated run, then uninstalls, then runs service-install.ps1 from staging, so the install no longer depends on the install folder that uninstall deletes. Dot-source is the literal form '. "$PSScriptRoot\fill-staging.ps1"' so DependencyScanner resolves it. Calls use the literal form too: '& "$PSScriptRoot\service-uninstall.ps1"' and '& "$PSScriptRoot\service-install.ps1"'.
When -SourceFolder equals staging, the copy is skipped only after a separate staging walk (owner, ACL, reparse, all entries), which refuses an untrusted folder. Overlapping source and staging paths are refused before any uninstall. Any failed fill or verify, or a staged copy missing service-install.ps1 or its .sha256, stops before uninstall.
Files: scripts/service-reinstall.ps1, scripts/service-reinstall.sha256 (repin), scripts/build-package.ps1 (elevated list: fill-staging.ps1, its .sha256, service-uninstall.ps1 and its .sha256), .aidevhelpers/elevated.json (pin fill-staging.sha256 and service-uninstall.sha256), installer/package.elevated.json pins if needed, src/Tray/Tray/tests/ServiceActionsTests.cs. src/Tray/Tray/src/ServiceActions.cs and TrayApp.cs are not changed.
- [ ] Red: reinstall with the install folder as source copies to staging before uninstall; the fake uninstall deletes the source and install still runs from staging.
- [ ] Red: source equal to staging skips the copy only after the staging walk, and does not delete its own source.
- [ ] Red: source equal to staging with an untrusted staging folder is refused before any uninstall.
- [ ] Red: overlapping source and staging paths are refused before any uninstall.
- [ ] Red: a failed fill or verify stops before uninstall.
- [ ] Red: a staged copy missing service-install.ps1 or its .sha256 stops before uninstall.
- [ ] Red: DependencyScanner resolves the literal dot-source and the staged set holds fill-staging.ps1, its pin, service-uninstall.ps1 and its pin.
- [ ] Guard (already green): reinstall refuses a source without AiDevHelpers.Host.exe before uninstalling; the seam keeps the admin check from blocking it.
- [ ] Implement; repin; tray tests green.

### Unit 3: dev-update-stage: separate key folder, UAC-only fill, strict -Version
Status: pending
Review: model=sonnet prompt=83bc6552a5ae
[high] "Never through the broker" is not enforced. A missing manifest entry is bypassed by allow-all, folder allow or user allow. Add a by-name hard refusal of fill-dev-staging.ps1 in Decide before those checks, with a red test under allow-all (src/ScriptHelper/src/RequestHandler.cs:271-294). [high] Nothing reads dev-private.pem; the package is signed beforehand and the Host needs only dev-public.key. The script copies the private key into updates\keys before icacls, under a tree that grants Users read (scripts/dev-update-stage.ps1:30-33, src/Updates/src/UpdatesFolderAcl.cs:22). Stop copying the private key anywhere. (Open question to the user.) [high] AiDevHelpersDevKeys has a trust check on read but no creation rule. A user can pre-create it, or a junction, and the fill writes keys into it. Use the same prepare function as unit 1 (no-follow remove, create with SD, verify before copy) for both roots, with red tests for the key root. [medium] A key-root manifest token needs Allowlist.cs, which expands only the staging token (src/ScriptHelper/src/Allowlist.cs:66-95). The broker must also walk the key root (RequestHandler.cs:261-266). Add both, with reds. [medium] "Rejects wildcards on the dev-update-stage arguments" conflicts with -Version, which must stay "*" (.aidevhelpers/elevated.json:7). Require tokens for -KeyDir and -PackageDir only. [medium] "dev-private.pem never reaches updates\<Version>" is already green with a normal package. Plant a .pem in the staged package and state the expected refusal. State that the public key still goes to updates\keys, where the Host loads it (src/Tray/Host/src/Program.cs:46). [medium] The -KeyDir, -PackageDir and pem reds have no stated seam, so the admin check fails them for the wrong reason (scripts/dev-update-stage.ps1:22-25). Put path validation and the copy plan in testable functions.

Dev keys live in a separate admin-only root, %ProgramData%\AiDevHelpersDevKeys, with its own trust check (owner, ACL, reparse, all entries) and its own manifest token. Staging holds only the package. Nothing in staging reaches updates\<Version> except the package; a red test asserts that no dev-private.pem reaches updates\<Version> or an install target.
scripts/fill-dev-staging.ps1 (new, pinned, shipped) copies a chosen dev package into staging and the keys into the key root. It runs only through a direct UAC prompt each time. It is not in the broker's manifest and no manifest entry may pass it a wildcard; a manifest test asserts that.
dev-update-stage.ps1 reads its key only from the key root and its package only from staging. The broker's source check covers dev-update-stage: InstallSourceRefusal gets its own six-argument branch (not the one-flag, two-argument case), and the Walk condition is extended. An admin-owned staging folder runs; an untrusted one is refused with the staging reason asserted.
-Version matches a strict regex that ends with \z (no trailing newline), for example ^\d+\.\d+\.\d+(-[A-Za-z0-9.-]+)?\z, and is validated in a testable function before the admin check, so "", ".", "..", "keys" and separators are refused with a specific message and nothing is removed. A valid value is a control test. -KeyDir and -PackageDir must equal their roots exactly.
Files: scripts/dev-update-stage.ps1 and .sha256 (repin), scripts/fill-dev-staging.ps1 and .sha256 (new), scripts/build-package.ps1, .aidevhelpers/elevated.json (no entry for fill-dev-staging), src/ScriptHelper/src/RequestHandler.cs (InstallSourceRefusal six-argument branch, Walk condition), src/ScriptHelper/tests/ManifestLocationTests.cs.
- [ ] Red: -Version of "", ".", "..", "keys", a rooted path, a separator, and a trailing newline is refused with the specific message; the validation function is tested directly, without elevation.
- [ ] Control: a valid version passes validation.
- [ ] Red: -KeyDir and -PackageDir other than their roots are refused.
- [ ] Red: a dev-private.pem never reaches updates\<Version> or an install target.
- [ ] Red: the broker refuses dev-update-stage when staging is not admin-owned, and an admin-owned staging runs.
- [ ] Red: SourceFolderManifestTests rejects wildcards on the dev-update-stage arguments and finds no fill-dev-staging entry.
- [ ] Implement; repin; approve-all for the worktree (needs the user's yes and one UAC).

### Unit 4: Approve sms-uninstall; every manifest script approved
Status: pending
Review: model=sonnet prompt=ef11ff1a8bbd
[low] No defect found. The sms-uninstall gap and the line 77 exit are real, and the red test fails for the right reason.

scripts/script-helper-install.ps1 approves service-install, service-uninstall and stop-broker, but not sms-uninstall, which installer/package.elevated.json and the repo manifest list. verify returns 1 for an unapproved script, so setup exits 5 at line 77 when the broker answers.
Add the approve line with the literal invocation "approve $Target 'sms-uninstall.ps1'", repin scripts/script-helper-install.sha256, and add a test that every script in installer/package.elevated.json has an approve line matching that invocation form, not only the file name.
- [ ] Red: text test that every installer/package.elevated.json script has an approve invocation.
- [ ] Implement; repin; tests green.

### Unit 5: Verify on an installed root
Status: pending
Review: model=sonnet prompt=b49c6e2f83ae
[low] Staging has no non-admin ACEs, so a non-elevated Get-Acl or walk is denied. The walk must run elevated, through a pinned script (CLAUDE.md, elevated scripts rule). [medium] Staging differs from the installed version after an in-app update or dev fill, and a brokered install or reinstall installs staging with no signature check. Open question to the user: accept, refresh or clear staging after use, or refuse older versions.

Needs the user's yes for the install. Run from wip, not the worktree branch.
- [ ] scripthelper verify on the installed root: every manifest script Approved. scripthelper verify does not check staging, so also run an explicit staging walk (Get-Acl on the staging and key roots: owner Administrators or SYSTEM, no non-admin ACEs, no reparse points) and record its result.
- [ ] One brokered install from staging, and one tray Reinstall, with the user's yes; record each result.
- [ ] Treat exit 2 (no broker answer) as not verified, and say so.
- [ ] Record any unapproved script or failed step as a new unit.
