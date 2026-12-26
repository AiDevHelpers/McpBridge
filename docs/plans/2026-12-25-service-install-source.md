# Fix the service-install wildcard source folder
State: implementing
Change: Review findings folded in, with two user answers: only %ProgramFiles%\AiDevHelpers is an accepted source (installer and local builds stage into it first); the repo's own manifest is restricted too. Enforcement moves into RequestHandler.Decide, which every allow path reaches.
Change: Unit 1 review and user answers: the accepted source is a separate admin-only staging folder, not the install target (reinstall and uninstall delete Program Files). Install never self-copies. bootstrap-debug-install.ps1 is restricted in this plan too.
Change: Unit 1 re-review and user answers: bootstrap uses -PackageDir, so the flag is per script; manifest-path refusals are red tests; ArgsMatch normalises like Decide and expands only the manifest pattern; staging accepts a user-writable source only when its manifest.json.sig verifies; dev-update-stage.ps1 is restricted in this plan with -Version validated.
Change: User chose the narrow scope after the nine-unit review: only the broker rule. Staging, signing, stage-package, installer and tray routing, uninstall, and dev-update-stage move to a follow-up plan. Consequence: broker-run service-install, service-reinstall and bootstrap-debug-install are refused until the follow-up plan provides the staging folder.
Change: Review of the narrowed plan and user answer: the path rule alone lets a user pre-create staging, so the broker also checks the staging folder and its parent (owner, no user write, no reparse points). Also: the request arg must be the expanded path, the refusal reason must classify as Stop, the manifest approvals are refreshed after the change, and the tests are labelled red or green by path.
Branch: plan/service-install-source
Worktree: F:\source\McpBridge-wt\service-install-source

## Units

### Unit 1: Broker accepts the install scripts only from an admin-owned staging folder
Status: pending

Scripts and flags: service-install.ps1 and service-reinstall.ps1 take -SourceFolder; bootstrap-debug-install.ps1 takes -PackageDir. Matched by file name from the resolved rel, case-insensitive. Rule in RequestHandler.Decide, inserted after line 248 (key) and before line 250, so allow-all, folder allow, user allow and the manifest all pass it. Args must be exactly [flag, folder]; positional, abbreviated and colon forms are refused. The manifest pattern holds the literal token %ProgramData%\AiDevHelpers\staging and only that token is expanded (from SpecialFolder.CommonApplicationData). The request arg must be the expanded path; a literal token in the request is refused. The folder must be raw-string equal (OrdinalIgnoreCase, trailing backslash trimmed; no Path.GetFullPath). Also required: the folder and its parent ProgramData\AiDevHelpers are owned by Administrators, SYSTEM or TrustedInstaller, no other SID has write, delete or change-permission on either, and neither is a reparse point. Refusals return a reason that RunFlow classifies as Stop (no allow-script prompt, RunFlow.cs:47-53).
- [ ] Red tests on the allow-all, folder-allow and user-allow paths (no parentheses in Program Files test paths): UNC, Program Files, a user-writable ProgramData lookalike, .. paths, a second flag, a literal *, positional, -Source, -SourceFolder:x, a literal token in the request.
- [ ] Red tests through the manifest path with [flag, "*"] (allowed today): UNC, Program Files, lookalike, .., literal *.
- [ ] Red test: a staging folder owned by a user, or with a user-SID write grant, or a reparse point, is refused even when the path matches; a parent with user write is refused.
- [ ] Green regression guards: the exact admin-owned folder with and without trailing backslash; second flag and positional already refused by the count or shape check on the manifest path.
- [ ] Normalise only the token pattern in ArgsMatch (not all args): case-insensitive flag name in both places.
- [ ] RunFlowTests case: the new refusal is Stop, not AllowScript.
- [ ] Implement; tests green. Files: src/ScriptHelper/src/RequestHandler.cs, Allowlist.cs, src/ScriptHelper/src/RunFlow.cs (classification only), src/ScriptHelper/tests. A renamed copy in another repo is not covered by name; say so in a test comment.

### Unit 2: Manifests carry the token; approvals refreshed
Status: pending

Replace the * value with the token for the three scripts in installer/package.elevated.json, scripts/build-package.ps1 (line 69) and the repo's .aidevhelpers/elevated.json (service-install, service-reinstall, bootstrap-debug-install at line 8).
- [ ] Test: each of the three scripts has args exactly [flag, token] in all three manifests (package manifests list only service-install; the build-package inline manifest is parsed as PowerShell); no * for -SourceFolder or -PackageDir.
- [ ] Editing the repo manifest changes its hash, so every approval fails with allowlist changed (RequestHandler.cs:303, ApprovalStore.cs:147). After the change lands: run approve-all for the repo with a chat yes and one UAC.
- [ ] bootstrap-debug-install.ps1 is not edited; its pin is unchanged (DebugBootstrapScriptTests.ItsPinMatchesIt).
- [ ] Tests green.

### Unit 3: Verify and record the follow-up
Status: pending

Verify-only. scripthelper verify prints status and path only, so args are checked from the file.
- [ ] Run build-package.ps1 (it needs the VSIX outputs) and check <out>\.aidevhelpers\elevated.json holds the token and no wildcard.
- [ ] In an elevated shell on the installed root, scripthelper verify reports the entries Approved. Note: script-helper-install.ps1 approves only service-install, service-uninstall and stop-broker; sms-uninstall.ps1 is listed in the manifest but not approved there. Name it or add the approval.
- [ ] Create the follow-up plan (staging folder population, signed-package trust, stage-package, installer and tray routing, uninstall, dev-update-stage, and the open questions on local-build trust, stale staging and dev key trust). Until it lands, broker-run service-install, service-reinstall and bootstrap run only when staging is admin-owned and populated by an elevated step, which nothing does yet.
