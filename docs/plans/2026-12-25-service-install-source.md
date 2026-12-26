# Fix the service-install wildcard source folder
State: implementing
Change: Review findings folded in, with two user answers: only %ProgramFiles%\AiDevHelpers is an accepted source (installer and local builds stage into it first); the repo's own manifest is restricted too. Enforcement moves into RequestHandler.Decide, which every allow path reaches.
Change: Unit 1 review and user answers: the accepted source is a separate admin-only staging folder, not the install target (reinstall and uninstall delete Program Files). Install never self-copies. bootstrap-debug-install.ps1 is restricted in this plan too.
Branch: plan/service-install-source
Worktree: F:\source\McpBridge-wt\service-install-source

## Units

### Unit 1: Broker refuses the three install scripts outside the staging folder
Status: pending

Scripts: service-install.ps1, service-reinstall.ps1, bootstrap-debug-install.ps1, matched by file name from the resolved rel, case-insensitive. Rule in RequestHandler.Decide, after key (RequestHandler.cs:246-249), before skipApproval (line 250), so allow-all, folder allow, user allow and the manifest all pass it. Args must be exactly ["-SourceFolder", <folder>]; positional, -Source and -SourceFolder:x forms are refused. <folder> must equal Environment.GetFolderPath(SpecialFolder.CommonApplicationData) + \AiDevHelpers\staging, compared as a raw string, OrdinalIgnoreCase, trailing backslash trimmed; no Path.GetFullPath.
- [ ] Failing tests through Decide on allow-all, folder allow and user allow: refused: UNC, a path under Program Files, a user-writable ProgramData lookalike, a path with .., a second -SourceFolder, the wildcard, positional, -Source, -SourceFolder:x.
- [ ] Accepted: the exact folder with and without trailing backslash. Manifest-path refusals already green by the count check: name them regression guards.
- [ ] ArgsMatch expands %ProgramData% on both sides, with a test.
- [ ] Implement Decide rule; tests green. Files: src/ScriptHelper/src/RequestHandler.cs, Allowlist.cs, src/ScriptHelper/tests. Note in the test: a renamed copy in another repo is not covered by name.

### Unit 2: service-install.ps1 checks the staging folder as a function
Status: pending

Move the source check into a function before the elevation check (scripts/service-install.ps1 lines 23-26 and check order), so a test can reach it. Rule: staging folder owned by Administrators, SYSTEM or TrustedInstaller; no other SID with write, delete or change-permission on the folder or its files; holds AiDevHelpers.Host.exe and AiDevHelpers.MCP.Http.exe. Never self-copies: source equal to the Program Files target is refused with exit 2.
- [ ] Failing tests (extraction as InstallerScriptTests.cs does for Get-PathValue; name the test file): user-SID write grant refused; admin-owned folder with the two files accepted; source equal to target refused.
- [ ] Implement the function; re-pin with -WritePin after review.
- [ ] Tests green; pin matches. Files: scripts/service-install.ps1, scripts/service-install.sha256, the new test file.

### Unit 3: Staging folder is filled by an elevated, pinned step
Status: pending

The tray is not elevated, so a pinned elevated step copies the package into staging with an admin-only ACL. New scripts/stage-package.ps1: copies a source package to %ProgramData%\AiDevHelpers\staging, applies the admin-only ACL as service-install.ps1 does for its target, refuses a user-writable source.
- [ ] Failing tests: stage refuses a user-writable source; stage applies the admin-only ACL.
- [ ] Implement; pin with -WritePin; approve in script-helper-install.ps1; add to installer/package.elevated.json and the build-package.ps1 manifest.
- [ ] Tests green. Files: scripts/stage-package.ps1, its pin, script-helper-install.ps1, manifests, tests.

### Unit 4: Installer and tray Install stage first, in one elevated run
Status: pending

installer/AiDevHelpers.iss:517 passes its temp folder {tmp}\pkg to service-install: change it to run stage-package.ps1 then service-install with the staging path. Tray Install (ServiceActions.cs:44-48, TrayApp.cs packageFolder) runs stage then install as one elevated run, one UAC.
- [ ] Failing tests: installer step passes the staging folder; tray Install issues one elevated run with stage then install; a tray run from outside the package folder is refused with a reason.
- [ ] Implement; tests green. Files: installer/AiDevHelpers.iss, src/Tray/Tray/src/TrayApp.cs, ServiceActions.cs, tests.

### Unit 5: Uninstall leaves the staging folder alone
Status: pending

Reinstall installs from staging, which uninstall must not touch. Check service-uninstall.ps1, which restores ProgramData state (per the tray plan).
- [ ] Failing test: uninstall with a staging folder present leaves it in place.
- [ ] Implement; re-pin with -WritePin; tests green. Files: scripts/service-uninstall.ps1, its pin, tests.

### Unit 6: Manifests and bootstrap-debug-install.ps1
Status: pending

Manifests carry -SourceFolder %ProgramData%\AiDevHelpers\staging (expanded in ArgsMatch, unit 1). Files: installer/package.elevated.json, scripts/build-package.ps1 (line 69), the repo's .aidevhelpers/elevated.json (service-install, service-reinstall, and bootstrap-debug-install at line 8 with -PackageDir "*").
- [ ] Failing test: build-package.ps1's inline manifest equals installer/package.elevated.json; no entry in either or in the repo manifest has "*" for -SourceFolder or -PackageDir.
- [ ] bootstrap-debug-install.ps1 gets the same staging rule, or its source moves to staging.
- [ ] Tests green.

### Unit 7: Verify the manifests and the approved entries
Status: pending

Verify-only. scripthelper verify prints status and path only, so args are checked from the file.
- [ ] Built .aidevhelpers\elevated.json and installer/package.elevated.json contain the staging value and no wildcard.
- [ ] In an elevated shell on the installed root, scripthelper verify reports the entries Approved.

### Unit 8: Live check
Status: pending

Needs the user's yes in chat before any elevated run. Expected UAC counts: (1) tray Install from the installed package: 1, installs. (2) scripthelper run service-install with -SourceFolder set to a user-writable ProgramData lookalike: refused, 0, reason printed. (3) Installer path: 1, installs from staging. (4) Reinstall from staging after uninstall: 1, staging survives. Out of scope: the broker-reuse plan, install-tool and install-workload routing, signed settings.
- [ ] Counts match the expectations above.
