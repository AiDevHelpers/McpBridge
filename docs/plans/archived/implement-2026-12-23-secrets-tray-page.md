# Implement: Tray secrets page and secret-use wiring (unit 13 of 2026-11-30-code-context-index-and-secrets)
Plan: docs/plans/2026-12-23-secrets-tray-page.md
Worktree: F:\source\McpBridge-wt\secrets-page
Branch: feat/secrets-tray-page

## Unit 1: Move the elevation manifest into .aidevhelpers

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

User decision 2026-12-23: the repo's .elevated.json moves to .aidevhelpers/elevated.json, next to the new .aidevhelpers/secrets.json. One path constant in ScriptHelper Core used by every reader and writer (RequestHandler, Allowlist, AllowlistVerifier, RunHost, InstallToolFiles, SetupStepBase, RepoOpenService, package scripts, installer/package.elevated.json target). No fallback to the old path: move the data. .gitignore changes from `.aidevhelpers/` to `.aidevhelpers/*` with negations so both manifests can be committed. Docs, SKILL.md and tool descriptions follow. Failing test first: a manifest at the new path is read and one at the old path is ignored. Note: approvals hash the manifest bytes, not its path; registered repos need the file moved, and a re-approve only if a bound value changes.

## Unit 2: Load the secrets manifest from the repo

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

A loader reads .aidevhelpers/secrets.json with SecretManifestParser: absent means no entries, oversize or malformed is an error that names no value, the path must stay inside the project root (no reparse point escape). Failing tests first.

## Unit 3: Secrets admin core and names index

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

ScriptHelper Core SecretsAdmin over SecretVault and SecretApprovalStore: put (add or rotate), remove, approve and revoke a manifest entry, protection mode. After each change it writes a user-readable index (secret names and passphrase flag, mode, approval status per registered project, last audit lines) that never holds a value. The vault folder stays Administrators-only. Failing tests first, including a canary value that must not appear in the index, audit or exceptions.

## Unit 4: Recovery export, restore and migrate

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Passphrase-encrypted recovery export (PBKDF2-SHA256 600k, AES-GCM), restore on any machine, migrate a named secret from .NET user secrets into the vault, and the plaintext warning text when a value is read from user secrets. Failing tests first: round trip, wrong passphrase, tampered file, canary never in errors.

## Unit 5: Elevated helper verbs and the value pipe

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

User decision (parent plan): each vault change runs a SHA-256-pinned elevated helper, one UAC prompt per action. Verbs on the single exe (elev secrets put|remove|approve|revoke|export|restore|migrate|refresh). A typed value or passphrase goes to the helper only over a tray-hosted one-shot pipe that checks the client process id; never argv, environment or a file. Over-the-shoulder UAC (helper runs as another account) is refused with a clear message. Failing tests first for the pipe protocol: wrong PID, second connection, timeout, oversize.

## Unit 6: Secrets tab and view model

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Tray tab and SecretsViewModel following IndexerViewModel: names (never values), protection mode, allowlist entries with approval status, recent audit lines; actions add or replace (password box), remove, rotate, revoke, approve, export, restore, migrate, refresh. Strings from resources. View model tests first, including that no canary value remains in view model text after an action.

## Unit 7: Broker secret-use request and caller

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

A new broker request kind runs SecretUseRunner with the vault and user-secrets sources, DeElevatedLauncher, audit to AuditLog and ask to SecretPromptAsker; output also passes the secret scanner (through a seam so ScriptHelper does not take CodeIndexHelper internals) before WriteResult. A client verb and an MCP tool let a caller request a use by secret name, executable, args, host and delivery; values are never accepted or returned. The tool is listed in docs/ide-bridge.md and mcp-tools.md. Failing tests first: canary never in the result file, audit, or reply.

## Unit 8: Close out

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

README, SKILL.md and SelfTest updates; lite gate; record what is not verified (memory-dump scan is not feasible; elevated and live tray checks need the person). Update the parent plan's unit 13 status. Commit, push the branch, merge into local wip.
