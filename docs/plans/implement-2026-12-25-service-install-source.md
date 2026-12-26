# Implement: Fix the service-install wildcard source folder
Plan: docs/plans/2026-12-25-service-install-source.md
Worktree: F:\source\McpBridge-wt\service-install-source
Branch: plan/service-install-source

Use the AiDevHelpers MCP tools for every step they cover, in the preferred IDE (ide_get_preferred; when none is stored, the IDE that has the solution open, else Visual Studio).

Build a changed project as soon as no other step or running unit will change it, or a project it uses, before its next test. Build only the changed projects and the test projects they affect, once, then test without building again. Clean and rebuild the solution only when an error blocks the work and a normal build cannot clear it.

## Unit 1: Broker refuses service-install and service-reinstall outside the install folder

Problem, checked: installer/package.elevated.json:3, scripts/build-package.ps1:69 and the repo's .aidevhelpers/elevated.json approve service-install.ps1 and service-reinstall.ps1 with args ["-SourceFolder", "*"]. Evaluate (Allowlist.cs:65-80) runs only on the manifest path; allow-all and folder allow set skipApproval before it (RequestHandler.cs:250-258), and user allow uses exact args (UserAllowStore). So the check goes in RequestHandler.Decide, before skipApproval, and applies to every path. Rule: for these two scripts, SourceFolder must resolve (code expands %ProgramFiles%, case-insensitive, trailing backslash normalised) to exactly <ProgramFiles>\AiDevHelpers. Failing tests first, through Decide: refused: UNC, C:\Users\x\Program Files\AiDevHelpers, a path with .., a second -SourceFolder, the wildcard; accepted: the exact folder, with and without trailing backslash. The count and arg-shape cases are already green (ArgsMatch count check): name them regression guards. Files: src/ScriptHelper/src/RequestHandler.cs (Decide, ~250-344), src/ScriptHelper/src/Allowlist.cs, src/ScriptHelper/tests. Done when: new cases red before, green after.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 2: service-install.ps1 checks the source folder as a function

Defence in depth on the install folder itself. Move the source check into a function, placed before the elevation check so it is reachable in a test. Rule: the folder and each of AiDevHelpers.Host.exe and AiDevHelpers.MCP.Http.exe must be owned by Administrators, SYSTEM or TrustedInstaller, and no other SID may hold write, delete or change-permission rights. Failing test first, extracted the way InstallerScriptTests.cs extracts Get-PathValue (name the new test file in code): a folder with a write grant to the user's own SID is refused with exit 2; an admin-owned folder with the two files is accepted. Files: scripts/service-install.ps1 (lines 23-26 and the elevation check order), the new test file. Re-pin with -WritePin after review. Done when: tests red before, green after; the pin matches the reviewed script.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 3: Manifests: fixed pattern, one source of truth

Manifests keep the -SourceFolder argument with the value %ProgramFiles%\AiDevHelpers; Decide (unit 1) does the expansion, so no build-time path is needed. Change installer/package.elevated.json:3, scripts/build-package.ps1:69, the repo's .aidevhelpers/elevated.json (service-install and service-reinstall entries) and the service-reinstall entry (when it lands, see its own plan). Failing test first: build-package.ps1's inline manifest equals installer/package.elevated.json, and no entry in either contains "*" for -SourceFolder. Files: installer/package.elevated.json, scripts/build-package.ps1, .aidevhelpers/elevated.json, tests. Done when: tests red before, green after.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 4: Installer and local builds stage into Program Files first

Consequence of the user's decision: only %ProgramFiles%\AiDevHelpers is accepted, so the installer (installer/AiDevHelpers.iss:517, which passes its temp folder {tmp}\pkg) and tray Install (TrayApp.cs packageFolder = AppContext.BaseDirectory) must install from that folder. The installer copies the package into Program Files before calling service-install with that path; a local build is copied there the same way. Failing tests first: the installer step passes the Program Files path; tray Install from a folder other than Program Files is refused with a reason. Files: installer/AiDevHelpers.iss, src/Tray/Tray/src/TrayApp.cs, ServiceActions.cs, tests. Done when: tests red before, green after.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 5: Verify the manifests and the approved entry

Verify-only unit. Check the built .aidevhelpers\elevated.json and installer/package.elevated.json contain the fixed pattern and no wildcard for -SourceFolder. Then, in an elevated shell on the installed root, run scripthelper verify and check the output reports the entries as Approved; verify prints status and path, never args, so the args are checked from the file. Done when: both checks pass on a built package.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 6: Live check

Needs the user's yes in chat before any elevated run. Cases with expected UAC counts: (1) tray Install from the installed package folder: 1 UAC, installs. (2) A user-writable lookalike folder named ...\Program Files\AiDevHelpers, run through scripthelper run service-install: refused by unit 1 with 0 UAC and the reason printed. (3) The installer path: 1 UAC, installs from Program Files. (4) A local build copied into Program Files then installed: 1 UAC. Out of scope: the broker-reuse plan (plan/elevation-broker-reuse), reinstall staging, install-tool and install-workload routing, signed settings. Done when: counts match.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.
