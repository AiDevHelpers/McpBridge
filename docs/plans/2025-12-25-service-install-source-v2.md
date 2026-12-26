# Broker accepts install scripts only from an admin-owned staging folder
State: implementing
Change: Unit 1 review and user answer: the staging root is its own admin-only root, %ProgramData%\AiDevHelpersStaging, not under the shared ProgramData\AiDevHelpers folder. The trust check covers the staging folder and every entry under it (owner, write incl. generic rights, reparse points); the parent check is dropped because ProgramData grants users folder creation. Test seams: optional RequestHandler constructor parameters for the base folder and the security reader; the rule is a pure function over DirectorySecurity.
Change: Unit 1 review: most token-manifest reds are already green (literal match refuses them); seams land first; token comparison is the same as the Decide rule (ordinal whole-pattern test, then OrdinalIgnoreCase with trimmed trailing backslash on the value), passed to Allowlist.Evaluate as an optional base; the trust rule is typed over FileSystemSecurity with a separate walker for reparse points and missing or unreadable folders; generic-rights tests are built from SDDL; the write mask includes TakeOwnership; the refusal reason is fed through RunPlanner in the test.
Branch: plan/service-install-source
Worktree: F:\source\McpBridge-wt\service-install-source

## Units

### Unit 1: Broker accepts the install scripts only from an admin-owned staging root
Status: done
Review: model=sonnet prompt=e426aa80a07b
[high] token-manifest reds mostly green today (literal match refuses them); only literal-token request is red. Folded: guards and reds split, reason asserted through RunPlanner. [medium] guards cannot compile until seams land. Folded: seams first, no rule. [medium] token comparison must match Decide's trim and case rule. Folded: ordinal whole-pattern test for the token, OrdinalIgnoreCase with trimmed trailing backslash on the value; base passed to Allowlist.Evaluate. [medium] trust rule must cover file entries (FileSystemSecurity); reparse and missing folder in a separate walker, no AllDirectories, exceptions become refusal. Folded. [medium] generic-rights ACEs cannot use FileSystemAccessRule; use SetSecurityDescriptorSddlForm. Folded. [medium] write mask must include TakeOwnership (WRITE_OWNER). Folded. [low] CREATOR OWNER wording: refused case is a non-inherit-only ACE. Folded. [low] flag comparison Ordinal, skip-path test for lower-case flag. Folded. [low] RunFlow test must feed the handler's real reason and keep request args out of it. Folded.
Commit: 1a4e4cb2

Scripts and flags: service-install.ps1 and service-reinstall.ps1 take -SourceFolder; bootstrap-debug-install.ps1 takes -PackageDir. Matched by file name from the resolved rel, case-insensitive. Rule in RequestHandler.Decide, after line 248 (key), before line 250 (so allow-all, folder allow, user allow and the manifest all pass it). Args must be exactly [flag, folder]; positional, abbreviated and colon forms are refused (flag compared Ordinal). Staging root = %ProgramData%\AiDevHelpersStaging. Manifest token: the whole pattern %ProgramData%\AiDevHelpersStaging, expanded from SpecialFolder.CommonApplicationData; matched in ArgsMatch by ordinal whole-pattern equality for the token, and the request value compared OrdinalIgnoreCase with a trailing backslash trimmed. Allowlist.Evaluate takes the optional base folder. Folder check: raw-string equal, no Path.GetFullPath.
- [ ] Seams first, no rule: optional RequestHandler constructor parameters (base folder, security reader) and an optional base on Allowlist.Evaluate; defaults are the real ones, so broker Program.cs:61 is unchanged. Name the staging field so it does not clash with _stagingRoot. Build and existing tests stay green.
- [ ] Guards, green once seams exist: exact folder with and without trailing backslash on skip paths and * manifests; second flag and positional on the manifest path (count and shape checks already refuse them).
- [ ] Red, skip paths (allow-all, folder allow, user allow with exact args and current fingerprint): UNC, Program Files without parentheses, a lookalike, .. paths, a second flag, a literal *, positional, -Source, -SourceFolder:x, a literal token in the request, a lower-case flag.
- [ ] Red, token manifest: literal-token request only (other cases are already refused by literal match; keep them as guards and assert the new reason).
- [ ] Trust rule as a pure function over FileSystemSecurity (typed so file and folder entries both work): owner must be Administrators, SYSTEM or TrustedInstaller; no other SID with write, delete, change-permission or TakeOwnership (WRITE_OWNER) bits, counting generic bits (GENERIC_WRITE, GENERIC_ALL); inherit-only CREATOR OWNER ignored; a non-inherit-only write ACE refuses; another inherit-only write grant refuses. Tests build generic-rights ACEs with SetSecurityDescriptorSddlForm (FileSystemAccessRule throws for 0x10000000), read back through GetAccessRules.
- [ ] Red trust tests: user owner refused; user-SID write refused; GENERIC_ALL for CREATOR OWNER on a non-inherit-only ACE refused; inherit-only CREATOR OWNER ignored; other inherit-only write refused; a user-writable file entry refused; TakeOwnership for a user refused.
- [ ] Separate walker (not AllDirectories): tests the root, then each entry before descending, for reparse points (IPathInspector, FakeInspector in tests); UnauthorizedAccessException and IOException become a refusal. Missing folder: refusal, no exception.
- [ ] RunFlow: feed the reason the handler actually returns through RunPlanner; assert Stop. The reason must not echo request args and must avoid the phrases RunPlanner treats as allow-able (RunFlow.cs:39-58).
- [ ] Implement; tests green. Files: src/ScriptHelper/src/RequestHandler.cs, Allowlist.cs, the new trust and walker types under src/ScriptHelper/src, src/ScriptHelper/tests. Test comment: a renamed copy of these scripts in any repo, under allow-all, folder allow or user allow, is not covered by name.

### Unit 2: Manifests carry the staging root; approvals refreshed
Status: done
Commit: 2bc23ca9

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
