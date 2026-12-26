# Fix the service-install wildcard source folder
State: implementing
Change: Review findings folded in, with two user answers: only %ProgramFiles%\AiDevHelpers is an accepted source (installer and local builds stage into it first); the repo's own manifest is restricted too. Enforcement moves into RequestHandler.Decide, which every allow path reaches.
Change: Unit 1 review and user answers: the accepted source is a separate admin-only staging folder, not the install target (reinstall and uninstall delete Program Files). Install never self-copies. bootstrap-debug-install.ps1 is restricted in this plan too.
Change: Unit 1 re-review and user answers: bootstrap uses -PackageDir, so the flag is per script; manifest-path refusals are red tests; ArgsMatch normalises like Decide and expands only the manifest pattern; staging accepts a user-writable source only when its manifest.json.sig verifies; dev-update-stage.ps1 is restricted in this plan with -Version validated.
Branch: plan/service-install-source
Worktree: F:\source\McpBridge-wt\service-install-source

## Units

### Unit 1: Broker refuses the install scripts outside the staging folder
Status: pending

Scripts and flags: service-install.ps1 and service-reinstall.ps1 use -SourceFolder; bootstrap-debug-install.ps1 uses -PackageDir (its param line 4, repo manifest line 8). Matched by file name from the resolved rel, case-insensitive. Rule in RequestHandler.Decide, after key (RequestHandler.cs:246-249), before skipApproval (line 250). Args must be exactly [flag, folder]; positional and abbreviated forms are refused. Folder must equal Environment.GetFolderPath(SpecialFolder.CommonApplicationData) + \AiDevHelpers\staging, raw string, OrdinalIgnoreCase, trailing backslash trimmed, no Path.GetFullPath.
- [ ] Red tests through Decide on allow-all, folder allow and user allow: UNC, a Program Files path, a user-writable ProgramData lookalike, a .. path, a second flag, a literal *, positional, -Source, -SourceFolder:x.
- [ ] Red tests through the manifest path with ["-SourceFolder", "*"] (allowed today): UNC, Program Files, lookalike, .., literal *.
- [ ] Green regression guards: exact folder with and without trailing backslash; second flag, positional and -Source forms already refused by the count or shape check.
- [ ] Normalise ArgsMatch the same way as Decide (case, trailing backslash), and expand only the manifest pattern, using SpecialFolder.CommonApplicationData; test through Allowlist.Evaluate.
- [ ] Implement; tests green. Files: src/ScriptHelper/src/RequestHandler.cs, Allowlist.cs, src/ScriptHelper/tests. Renamed copies in other repos are not covered by name; say so in a test comment.

### Unit 2: service-install.ps1 checks the staging folder as a function
Status: pending

Move the source check into a function before the elevation check (scripts/service-install.ps1 lines 23-26 and check order), so a test can reach it. Rule: staging folder owned by Administrators, SYSTEM or TrustedInstaller; no other SID with write, delete or change-permission on the folder or its files; holds AiDevHelpers.Host.exe and AiDevHelpers.MCP.Http.exe. Never self-copies: source equal to the Program Files target is refused with exit 2.
- [ ] Failing tests (extraction as InstallerScriptTests.cs does for Get-PathValue; name the test file): user-SID write grant refused; admin-owned folder with the two files accepted; source equal to target refused.
- [ ] Implement; re-pin with -WritePin after review.
- [ ] Tests green; pin matches. Files: scripts/service-install.ps1, scripts/service-install.sha256, the new test file.

### Unit 3: stage-package.ps1 verifies the signed manifest before staging
Status: pending

Packages start from user-writable folders (installer temp folder, extracted package, debug artifacts). The elevated stage step copies a package to staging only if its manifest.json.sig verifies against the trusted key shipped in Program Files (admin-owned). Unsigned, tampered and wrong-key packages are refused. Staging gets the admin-only ACL, as service-install.ps1 applies to its target. New scripts/stage-package.ps1, pinned, approved in script-helper-install.ps1, listed in installer/package.elevated.json and the build-package.ps1 manifest.
- [ ] Failing tests: unsigned refused; tampered refused; wrong key refused; valid signature accepted and admin-only ACL applied.
- [ ] Implement; -WritePin; approve; tests green. Files: scripts/stage-package.ps1, its pin, script-helper-install.ps1, manifests, tests.

### Unit 4: Installer and tray Install stage first, in one elevated run
Status: pending

installer/AiDevHelpers.iss:517 passes {tmp}\pkg to service-install: change it to run stage-package.ps1 then service-install with the staging path. Tray Install (ServiceActions.cs:44-48, TrayApp.cs packageFolder) runs stage then install as one elevated run, one UAC.
- [ ] Failing tests: installer step passes the staging folder; tray Install issues one elevated run with stage then install; a tray run from outside the package folder is refused with a reason.
- [ ] Implement; tests green. Files: installer/AiDevHelpers.iss, src/Tray/Tray/src/TrayApp.cs, ServiceActions.cs, tests.

### Unit 5: Uninstall leaves the staging folder alone
Status: pending

Reinstall installs from staging, which uninstall must not touch. Check service-uninstall.ps1 (restores ProgramData state per the tray plan).
- [ ] Failing test: uninstall with a staging folder present leaves it in place.
- [ ] Implement; re-pin with -WritePin; tests green. Files: scripts/service-uninstall.ps1, its pin, tests.

### Unit 6: Manifests and bootstrap-debug-install.ps1
Status: pending

Manifests carry the staging folder for -SourceFolder (and -PackageDir for bootstrap), expanded in ArgsMatch (unit 1). Files: installer/package.elevated.json, scripts/build-package.ps1 (line 69), the repo's .aidevhelpers/elevated.json (service-install, service-reinstall, bootstrap-debug-install line 8).
- [ ] Failing test: build-package.ps1's inline manifest equals installer/package.elevated.json; no entry in either or in the repo manifest has * for -SourceFolder or -PackageDir.
- [ ] bootstrap-debug-install.ps1 gets the same staging rule, using -PackageDir.
- [ ] Tests green.

### Unit 7: dev-update-stage.ps1 is fixed-folder and validates -Version
Status: pending

Its manifest entry takes * for -KeyDir, -PackageDir and -Version. -Version is joined into a path before an elevated Remove-Item -Recurse, so ..\.. can delete outside the updates folder. Fix: -Version must match a strict pattern (digits and dots), -KeyDir and -PackageDir must resolve to fixed admin-only locations; manifest entry narrowed to match; Decide rule as in unit 1 for the script.
- [ ] Failing tests: .. in -Version refused; a path outside the fixed folder refused; a valid version accepted.
- [ ] Implement; -WritePin on the script's pin; tests green. Files: the script under scripts/, its pin, manifests, tests.

### Unit 8: Verify the manifests and the approved entries
Status: pending

Verify-only. scripthelper verify prints status and path only, so args are checked from the file.
- [ ] Built .aidevhelpers\elevated.json and installer/package.elevated.json contain the staging values and no wildcard.
- [ ] In an elevated shell on the installed root, scripthelper verify reports the entries Approved.

### Unit 9: Live check
Status: pending

Needs the user's yes in chat before any elevated run. Expected UAC counts: (1) tray Install from the installed package: 1, installs. (2) scripthelper run service-install with -SourceFolder set to a user-writable ProgramData lookalike: refused, 0, reason printed. (3) Installer path: 1, installs from staging. (4) Reinstall from staging after uninstall: 1, staging survives. Out of scope: the broker-reuse plan, install-tool and install-workload routing, signed settings.
- [ ] Counts match the expectations above.
