# Staging root for the elevated install scripts
State: implementing
Branch: plan/staging-root
Worktree: F:\source\McpBridge-wt\plan-staging-root
Concurrency: e005f9e0e6bf

## Units

### Unit 1: Staging root creator (elevated, pinned)
Status: pending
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
