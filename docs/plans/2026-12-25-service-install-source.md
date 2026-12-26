# Fix the service-install wildcard source folder
State: draft

## Units

### Unit 1: Broker refuses service-install with any source but the package folder
Status: pending

Problem, checked in code: installer/package.elevated.json:3 and scripts/build-package.ps1:69 approve service-install.ps1 with args ["-SourceFolder", "*"], so any same-user request can install a LocalSystem service from any folder with no prompt. Allowlist.Evaluate matches args with GlobMatch (Allowlist.cs:65-80); '*' matches any value without shell metacharacters. Failing tests first (ScriptHelper tests, allowlist and request handler): (a) the manifest entry refuses -SourceFolder with a user-writable folder, a UNC path, a second -SourceFolder, and extra args; (b) it accepts only the package folder pattern. Pattern: *\Program Files\AiDevHelpers (the install location the tray and installer use today). Files: installer/package.elevated.json, scripts/build-package.ps1 (line 69), tests under src/ScriptHelper/tests. Done when: tests red before the manifest change, green after.

### Unit 2: service-install.ps1 refuses a user-writable source
Status: pending

Defence in depth, because the manifest pattern alone accepts a folder named like the install location on any drive. Failing test first (script tests, the existing harness): a -SourceFolder whose ACL grants Users or Authenticated Users write is refused with exit code 2 before any copy; a folder whose owner is Administrators or SYSTEM and that holds the three published files is accepted. Change scripts/service-install.ps1 only at the source check (lines 23-26). Re-pin with -WritePin, review the diff first. Files: scripts/service-install.ps1, scripts/service-install.sha256, the script test file. Done when: tests red before, green after; the pin matches the reviewed script.

### Unit 3: Folder and allow-all grants cannot widen service-install
Status: pending

The folder grant (AllowlistVerifier.cs:41-46, FolderAllowStore) and allow-all (AllowAllStore) match a script path with any args. A user-approved folder glob that covers the package folder would therefore let service-install run with any source. Decision in this plan: Allowlist.Evaluate refuses service-install.ps1 with any argument outside the package pattern, on every path (manifest, user allow, allow-all, folder allow), so no grant can widen it. Failing tests first: the same argument cases as unit 1 through each path. Files: src/ScriptHelper/src/Allowlist.cs, AllowlistVerifier.cs, tests. Done when: tests red before, green after. Open for the user: whether a folder grant should ever be able to cover service-install at all; the plan assumes no.

### Unit 4: Re-pin and approve the changed manifest
Status: pending

Scripts that change get a reviewed -WritePin: scripts/service-install.ps1 (unit 2). The manifest files are not pinned, but the approval records the entry, so script-helper-install.ps1 approves service-install.ps1 again after the package is rebuilt (its approval line, lines 63-64, is unchanged). Build the package from this branch, then check the approved entry with scripthelper verify. Files: scripts/service-install.sha256, installer/package.elevated.json. Done when: scripthelper verify on the built package reports the entry with the package-folder pattern and no wildcard.

### Unit 5: Live check and exceptions
Status: pending

Live checks need the user's yes in chat before any elevated run. Cases, with expected results: (1) tray Install from the installed package: one UAC, service installs from the package folder; (2) scripthelper run service-install with -SourceFolder pointing at a user-writable folder: refused, zero UAC, reason printed; (3) the same with the wildcard value: refused. Record the counts. Out of scope: the broker-reuse plan (plan/elevation-broker-reuse), reinstall staging, install-tool and install-workload routing, signed settings. Done when: the three cases match their expected results.
