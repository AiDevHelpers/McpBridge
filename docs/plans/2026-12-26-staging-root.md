# Staging root for the elevated install scripts
State: implementing
Branch: plan/staging-root
Worktree: F:\source\McpBridge-wt\plan-staging-root
Concurrency: e005f9e0e6bf

## Units

### Unit 1: Staging root creator (elevated, pinned)
Status: pending
Review: model=sonnet prompt=183dff583b94
[high] "Refuses only when not admin-owned" accepts an existing admin-owned root that still has inherited ProgramData user create/write ACEs, or user-planted or user-owned children -- on an existing root, refuse unless it and every entry already pass the full trust rule (StagingFolderTrust.Walk), refusing on any failure. -- fix in unit body [high] A junction, symlink or file pre-planted at the path is not covered -- refuse any reparse point or non-directory before reading or writing ACLs; add a red test with a junction. -- fix in unit body [high] Check-then-create race: create atomically with the security descriptor (Win32 CreateDirectory with SECURITY_ATTRIBUTES, fails if it exists), then re-verify owner, DACL, not a reparse point, and empty. -- fix in unit body [high] Red test cannot run unelevated (cannot create an Administrators-owned root): have the script expose dot-sourceable functions that build the DirectorySecurity and judge an existing one; test the built descriptor with StagingFolderTrust.Refusal in ScriptHelper tests; real creation goes in an elevated-category test or Unit 4. -- fix in unit body [medium] Take no path parameter on the run path (only -WritePin; test seams via functions); resolve the path with [Environment]::GetFolderPath('CommonApplicationData'), matching the broker. -- fix in unit body [medium] Set the owner explicitly to S-1-5-32-544; compare owner and ACEs by SID only, not name regex. -- fix in unit body [medium] ACL: disable inheritance without preserving inherited ACEs; grant only S-1-5-32-544 and S-1-5-18 FullControl with ContainerInherit,ObjectInherit. -- fix in unit body [low] Parent check: check only that the parent's owner is a trusted SID and it is not a reparse point (ProgramData grants Users create, so the full trust rule would always fail). -- fix in unit body [low] Pin: scripts/staging-root-create.sha256 (uppercase SHA-256, ascii); -WritePin and hash check first (exit 4 on mismatch), then elevation check, all in try/catch, no Read-Host; pin test like DebugBootstrapScriptTests.ItsPinMatchesIt; self-contained, no lib dot-sources; Unit 3 manifest lists it in pins. -- fix in unit body QUESTION: If the root already exists, admin-owned but failing the full trust rule or not empty, should the script refuse, or repair the ACL and clear it? QUESTION: Should Users get no access at all (as the plan says), or ReadAndExecute as service-install.ps1 grants on its folders?
Depends: none

Adds scripts/staging-root-create.ps1: creates %ProgramData%\AiDevHelpersStaging with an admin-only ACL (Administrators and SYSTEM only, no user write, no user-owned parent). Refuses when the folder exists and is not admin-owned. Its SHA-256 is pinned like the other elevated scripts; a pin test fails on edit.
- [ ] Red: the creator refuses an existing user-owned root, and creates a root whose ACL passes the broker trust rule (FileSystemSecurity check from Unit 1 of 2025-12-25-service-install-source-v2).
- [ ] Green: implement the script and its pin; the trust rule test passes on the created root.
- [ ] Tests green in the worktree.

### Unit 2: Dev package staging (local build, dev key)
Status: pending
Depends: none

Adds scripts/staging-root-populate.ps1: copies a local debug package (AiDevHelpers.Host.exe, AiDevHelpers.MCP.Http.exe and the rest of artifacts/package) into the staging root, then re-runs the trust walker on every entry. Signs nothing; trust comes from the machine-local dev key already decided in 2026-11-27-tray-consolidated (Ed25519, admin-only key folder).
- [ ] Red: populate refuses a missing Host.exe, a user-writable entry, and a reparse point in the copy.
- [ ] Green: implement; the copy is verified before the broker is asked to run the install.
- [ ] Tests green in the worktree.

### Unit 3: Manifest and approvals for the two staging scripts
Status: pending
Depends: 1, 2

Adds both scripts to the repo manifest (.aidevhelpers/elevated.json) with exact args; the manifest pin and approvals change, so approve-all runs once after a chat yes.
- [ ] Test: each staging script has its args exactly listed and no wildcard in its manifest entry.
- [ ] Run approve-all for the worktree with a chat yes and one UAC prompt.
- [ ] Tests green.

### Unit 4: Install from the staging root and record the follow-up
Status: pending
Depends: 1, 2, 3

Runs staging-root-create, then staging-root-populate, then service-install.ps1 -SourceFolder %ProgramData%\AiDevHelpersStaging (the verify-wip package from wip). Records the remaining follow-up (signed release packages, stage-package, uninstall) in docs/plans/2025-12-25-service-install-source-v2.md Unit 3.
- [ ] Each elevated step runs only after the user's yes in chat, with one UAC prompt each.
- [ ] Service install reports the entries Approved; the plan's Unit 3 follow-up is updated.
