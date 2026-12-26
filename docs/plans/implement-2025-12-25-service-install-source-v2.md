# Implement: Broker accepts install scripts only from an admin-owned staging folder
Plan: docs/plans/2025-12-25-service-install-source-v2.md
Worktree: F:\source\McpBridge-wt\service-install-source
Branch: plan/service-install-source

Use the AiDevHelpers MCP tools for every step they cover, in the preferred IDE (ide_get_preferred; when none is stored, the IDE that has the solution open, else Visual Studio).

Build a changed project as soon as no other step or running unit will change it, or a project it uses, before its next test. Build only the changed projects and the test projects they affect, once, then test without building again. Clean and rebuild the solution only when an error blocks the work and a normal build cannot clear it.

## Unit 1: Broker accepts the install scripts only from an admin-owned staging folder

Scripts and flags: service-install.ps1 and service-reinstall.ps1 take -SourceFolder; bootstrap-debug-install.ps1 takes -PackageDir. Matched by file name from the resolved rel, case-insensitive. Rule in RequestHandler.Decide, inserted after line 248 (key) and before line 250, so allow-all, folder allow, user allow and the manifest all pass it. Args must be exactly [flag, folder]; positional, abbreviated and colon forms are refused. The manifest pattern holds the literal token %ProgramData%\AiDevHelpers\staging and only that token is expanded (from SpecialFolder.CommonApplicationData). The request arg must be the expanded path; a literal token in the request is refused. The folder must be raw-string equal (OrdinalIgnoreCase, trailing backslash trimmed; no Path.GetFullPath). Also required: the folder and its parent ProgramData\AiDevHelpers are owned by Administrators, SYSTEM or TrustedInstaller, no other SID has write, delete or change-permission on either, and neither is a reparse point. Refusals return a reason that RunFlow classifies as Stop (no allow-script prompt, RunFlow.cs:47-53).
- [ ] Red tests on the allow-all, folder-allow and user-allow paths (no parentheses in Program Files test paths): UNC, Program Files, a user-writable ProgramData lookalike, .. paths, a second flag, a literal *, positional, -Source, -SourceFolder:x, a literal token in the request.
- [ ] Red tests through the manifest path with [flag, "*"] (allowed today): UNC, Program Files, lookalike, .., literal *.
- [ ] Red test: a staging folder owned by a user, or with a user-SID write grant, or a reparse point, is refused even when the path matches; a parent with user write is refused.
- [ ] Green regression guards: the exact admin-owned folder with and without trailing backslash; second flag and positional already refused by the count or shape check on the manifest path.
- [ ] Normalise only the token pattern in ArgsMatch (not all args): case-insensitive flag name in both places.
- [ ] RunFlowTests case: the new refusal is Stop, not AllowScript.
- [ ] Implement; tests green. Files: src/ScriptHelper/src/RequestHandler.cs, Allowlist.cs, src/ScriptHelper/src/RunFlow.cs (classification only), src/ScriptHelper/tests. A renamed copy in another repo is not covered by name; say so in a test comment.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 2: Manifests carry the token; approvals refreshed

Replace the * value with the token for the three scripts in installer/package.elevated.json, scripts/build-package.ps1 (line 69) and the repo's .aidevhelpers/elevated.json (service-install, service-reinstall, bootstrap-debug-install at line 8).
- [ ] Test: each of the three scripts has args exactly [flag, token] in all three manifests (package manifests list only service-install; the build-package inline manifest is parsed as PowerShell); no * for -SourceFolder or -PackageDir.
- [ ] Editing the repo manifest changes its hash, so every approval fails with allowlist changed (RequestHandler.cs:303, ApprovalStore.cs:147). After the change lands: run approve-all for the repo with a chat yes and one UAC.
- [ ] bootstrap-debug-install.ps1 is not edited; its pin is unchanged (DebugBootstrapScriptTests.ItsPinMatchesIt).
- [ ] Tests green.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 3: Verify and record the follow-up

Verify-only. scripthelper verify prints status and path only, so args are checked from the file.
- [ ] Run build-package.ps1 (it needs the VSIX outputs) and check <out>\.aidevhelpers\elevated.json holds the token and no wildcard.
- [ ] In an elevated shell on the installed root, scripthelper verify reports the entries Approved. Note: script-helper-install.ps1 approves only service-install, service-uninstall and stop-broker; sms-uninstall.ps1 is listed in the manifest but not approved there. Name it or add the approval.
- [ ] Create the follow-up plan (staging folder population, signed-package trust, stage-package, installer and tray routing, uninstall, dev-update-stage, and the open questions on local-build trust, stale staging and dev key trust). Until it lands, broker-run service-install, service-reinstall and bootstrap run only when staging is admin-owned and populated by an elevated step, which nothing does yet.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.
