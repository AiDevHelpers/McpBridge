# Fix the service-install wildcard source folder
State: implementing
Change: Review findings folded in, with two user answers: only %ProgramFiles%\AiDevHelpers is an accepted source (installer and local builds stage into it first); the repo's own manifest is restricted too. Enforcement moves into RequestHandler.Decide, which every allow path reaches.
Change: Unit 1 review and user answers: the accepted source is a separate admin-only staging folder, not the install target (reinstall and uninstall delete Program Files). Install never self-copies. bootstrap-debug-install.ps1 is restricted in this plan too.
Change: Unit 1 re-review and user answers: bootstrap uses -PackageDir, so the flag is per script; manifest-path refusals are red tests; ArgsMatch normalises like Decide and expands only the manifest pattern; staging accepts a user-writable source only when its manifest.json.sig verifies; dev-update-stage.ps1 is restricted in this plan with -Version validated.
Change: User chose the narrow scope after the nine-unit review: only the broker rule. Staging, signing, stage-package, installer and tray routing, uninstall, and dev-update-stage move to a follow-up plan. Consequence: broker-run service-install, service-reinstall and bootstrap-debug-install are refused until the follow-up plan provides the staging folder.
Branch: plan/service-install-source
Worktree: F:\source\McpBridge-wt\service-install-source

## Units

### Unit 1: Broker accepts the install scripts only from the exact staging folder
Status: pending

Scripts and flags: service-install.ps1 and service-reinstall.ps1 take -SourceFolder; bootstrap-debug-install.ps1 takes -PackageDir. Matched by file name from the resolved rel, case-insensitive. Rule in RequestHandler.Decide, after key (RequestHandler.cs:246-249), before skipApproval (line 250). Args must be exactly [flag, folder]; positional and abbreviated forms are refused. Folder must equal the literal token %ProgramData%\AiDevHelpers\staging, expanded only from SpecialFolder.CommonApplicationData, compared as a raw string, OrdinalIgnoreCase, trailing backslash trimmed, no Path.GetFullPath. Nothing else is expanded.
- [ ] Red tests through Decide on allow-all, folder allow and user allow: UNC, a Program Files path, a user-writable ProgramData lookalike, a .. path, a second flag, a literal *, positional, -Source, -SourceFolder:x.
- [ ] Red tests through the manifest path with ["-SourceFolder", "*"] (allowed today): UNC, Program Files, lookalike, .., literal *.
- [ ] Green regression guards: the exact folder with and without trailing backslash; second flag and positional already refused by the count or shape check.
- [ ] Normalise ArgsMatch the same way as Decide; expand only the manifest token; test through Allowlist.Evaluate.
- [ ] Implement; tests green. Files: src/ScriptHelper/src/RequestHandler.cs, Allowlist.cs, src/ScriptHelper/tests. Note in a test comment that a renamed copy in another repo is not covered by name.

### Unit 2: Manifests carry the staging token
Status: pending

Replace the * value with the literal token for the three scripts. Files: installer/package.elevated.json, scripts/build-package.ps1 (line 69), the repo's .aidevhelpers/elevated.json (service-install, service-reinstall, bootstrap-debug-install at line 8).
- [ ] Red test: no entry in either manifest or the repo manifest has * for -SourceFolder or -PackageDir (the build-package equals-package.elevated.json half is already green; label it).
- [ ] Tests green. bootstrap-debug-install.ps1 is not edited; its pin is unchanged (DebugBootstrapScriptTests.ItsPinMatchesIt).

### Unit 3: Verify and record the follow-up
Status: pending

Verify-only. scripthelper verify prints status and path only, so args are checked from the file.
- [ ] Built manifests contain the token and no wildcard.
- [ ] Record in docs/plans: a follow-up plan for the staging folder, the signed-package trust, stage-package, installer and tray routing, uninstall, dev-update-stage, and the open questions (local build trust, stale staging, dev key trust). Say that broker-run service-install, service-reinstall and bootstrap are refused until it lands.
