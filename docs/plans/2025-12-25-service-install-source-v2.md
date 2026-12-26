# Broker accepts install scripts only from an admin-owned staging folder
State: implementing
Change: Unit 1 review and user answer: the staging root is its own admin-only root, %ProgramData%\AiDevHelpersStaging, not under the shared ProgramData\AiDevHelpers folder. The trust check covers the staging folder and every entry under it (owner, write incl. generic rights, reparse points); the parent check is dropped because ProgramData grants users folder creation. Test seams: optional RequestHandler constructor parameters for the base folder and the security reader; the rule is a pure function over DirectorySecurity.
Branch: plan/service-install-source
Worktree: F:\source\McpBridge-wt\service-install-source

## Units

### Unit 1: Broker accepts the install scripts only from an admin-owned staging root
Status: pending

Scripts and flags: service-install.ps1 and service-reinstall.ps1 take -SourceFolder; bootstrap-debug-install.ps1 takes -PackageDir. Matched by file name from the resolved rel, case-insensitive. Rule in RequestHandler.Decide, inserted after line 248 (key) and before line 250, so allow-all, folder allow, user allow and the manifest all pass it. Args must be exactly [flag, folder]; positional, abbreviated and colon forms are refused. The manifest pattern is the whole value %ProgramData%\AiDevHelpersStaging (token expanded from SpecialFolder.CommonApplicationData only when the whole pattern equals it; no wildcard inside the token). The request arg must be the expanded path; a literal token in the request is refused. The folder must be raw-string equal (OrdinalIgnoreCase, trailing backslash trimmed; no Path.GetFullPath). Trust rule, a pure function over DirectorySecurity: the folder and every entry under it are owned by Administrators, SYSTEM or TrustedInstaller; no other SID holds write, delete or change-permission, counting generic bits (GENERIC_WRITE, GENERIC_ALL); inherit-only CREATOR OWNER is ignored, other inherit-only write grants refuse; no entry is a reparse point. A missing or unreadable folder is a refusal, not an exception. Refusals return a reason that RunFlow classifies as Stop (no allow-script prompt, RunFlow.cs:47-53); the reason must avoid the phrases RunPlanner treats as allow-able.
- [ ] Red tests on allow-all, folder-allow and user-allow (user-allow entries hold the exact args and the current fingerprint): UNC, Program Files without parentheses, a lookalike, .. paths, a second flag, a literal *, positional, -Source, -SourceFolder:x, a literal token in the request.
- [ ] Red tests through a token manifest approved with RegisterAndApprove-style setup: UNC, Program Files, lookalike, .., literal *, literal-token request, lower-case flag.
- [ ] Red trust tests on in-memory DirectorySecurity: user owner refused; user-SID write refused; GENERIC_ALL for CREATOR OWNER refused; inherit-only CREATOR OWNER ignored; other inherit-only write refused; file entry user-writable refused; reparse point refused; missing folder refused without exception.
- [ ] Green regression guards: exact folder with and without trailing backslash on skip paths and * manifests (split: red through the token manifest); second flag and positional on the manifest path.
- [ ] Test seams: optional constructor parameters on RequestHandler for the base folder and the security reader (defaults are the real ones, so broker Program.cs:61 is unchanged). Name the staging field so it does not clash with _stagingRoot (the per-run script copy folder). Reuse IPathInspector/FakeInspector for reparse points.
- [ ] RunFlowTests case: the new refusal classifies as Stop; keep as guard.
- [ ] Implement; tests green. Files: src/ScriptHelper/src/RequestHandler.cs, Allowlist.cs, src/ScriptHelper/src/RunFlow.cs (no edit expected), src/ScriptHelper/tests. Test comment: a renamed copy of these scripts in any repo, under allow-all, folder allow or user allow, is not covered by name.

### Unit 2: Manifests carry the staging root; approvals refreshed
Status: pending

Replace the * value with %ProgramData%\AiDevHelpersStaging for the three scripts in installer/package.elevated.json, scripts/build-package.ps1 (line 69) and the repo's .aidevhelpers/elevated.json (service-install, service-reinstall, bootstrap-debug-install at line 8).
- [ ] Test: each of the three scripts has args exactly [flag, token] in all three manifests (the build-package inline manifest parsed as PowerShell); no * for -SourceFolder or -PackageDir.
- [ ] Editing the repo manifest changes its hash, so approvals fail with allowlist changed (RequestHandler.cs:303, ApprovalStore.cs:147). After the change lands: approve-all for the repo with a chat yes and one UAC.
- [ ] bootstrap-debug-install.ps1 is not edited; its pin is unchanged (DebugBootstrapScriptTests.ItsPinMatchesIt).
- [ ] Tests green.

### Unit 3: Verify and record the follow-up
Status: pending

Verify-only. scripthelper verify prints status and path only, so args are checked from the file.
- [ ] Run build-package.ps1 (needs the VSIX outputs) and check <out>\.aidevhelpers\elevated.json holds the staging token and no wildcard.
- [ ] In an elevated shell on the installed root, scripthelper verify reports the entries Approved. script-helper-install.ps1 approves only service-install, service-uninstall and stop-broker; sms-uninstall.ps1 is in the manifest but not approved. Name it or add the approval.
- [ ] Record the follow-up plan: populating AiDevHelpersStaging by an elevated step (creating the root with the admin-only ACL), signed-package trust, stage-package, installer and tray routing, uninstall, dev-update-stage, and the open questions on local-build trust, stale staging and dev key trust. Until it lands, the broker refuses these three scripts through any path, because nothing creates a passing staging root.
