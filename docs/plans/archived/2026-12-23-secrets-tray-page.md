# Tray secrets page and secret-use wiring (unit 13 of 2026-11-30-code-context-index-and-secrets)
State: archived
Change: Folded in the Sonnet security review: private vault ACL, pipe and prompt server checks, request fields bound to the approval, installed-only elevated helper; the manifest move goes late because the installed broker reads only the old path.
Branch: feat/secrets-tray-page
Worktree: F:\source\McpBridge-wt\secrets-page

## Units

### Unit 1: Load the secrets manifest from the repo
Status: done
Review: model=sonnet prompt=3d90a7a609e2
Whole-plan Sonnet review: reject reparse points on folder and file (PathRules is string-only), read once with a size cap. {{arg}} accepts URLs with an unenforced host, so note that in docs. Folded into the unit.
Commit: bf100801

A loader reads .aidevhelpers/secrets.json with SecretManifestParser. Absent means no entries; oversize or malformed is an error naming no value. PathRules is string-only, so reject reparse points on both the folder and the file, and read once with a size cap. .gitignore changes from `.aidevhelpers/` to `.aidevhelpers/*` with a negation for secrets.json. Failing tests first.

### Unit 2: Private vault ACL, admin core and index
Status: done
Review: model=sonnet prompt=dfe74299f28f
Whole-plan Sonnet review: AdminOnlyDirectory lets Users read, so the vault needs an Administrators+SYSTEM-only ACL and check; index in DataRoot written atomically; sanitize AuditLog.Append; approve takes the entry hash seen; cross-process mutex and unique temp names; broker reopens the vault per request. Folded into the unit.
Commit: 79d4be28

The vault folder gets a protected Administrators+SYSTEM only ACL with a matching 'private' check (AdminOnlyDirectory lets Users read, and DPAPI is LocalMachine, so today any local user could decrypt). SecretsAdmin over SecretVault and SecretApprovalStore: put or rotate, remove, approve (takes the entry hash the person saw; refuses if the manifest now differs), revoke, mode. Vault writes take a cross-process mutex with unique temp names. The names-and-audit index lives in DataRoot (admin write, user read), written atomically, never a value. AuditLog.Append strips control characters so a logged field cannot forge lines. Failing tests first, with a canary.

### Unit 3: Recovery export, restore and migrate
Status: done
Review: model=sonnet prompt=98f2cb251043
Whole-plan Sonnet review: fresh salt and nonce, header as AAD, capped iterations and size; copy passphrase entries as ciphertext; the elevated helper writes no user-chosen path; migrate must delete the plaintext entry. So the plaintext entry is removed by the unelevated tray after the elevated put succeeds, not by the helper.
Commit: ad57ee23

Export: fresh salt and nonce, header (version, iterations) as AAD, passphrase of 12 or more characters; restore caps iterations and size; passphrase-sealed entries are copied as ciphertext. The helper returns the encrypted blob over the pipe and the tray saves it; restore sends the blob the same way. Migrate from user secrets deletes the plaintext entry (user secrets are looked up first), refuses reparse points, and has the plaintext warning text. Failing tests first.

### Unit 4: Elevated helper verbs and the value pipe
Status: done
Review: model=sonnet prompt=b5f00854e0b0
Whole-plan Sonnet review: confirm action, secret and target in the elevated window; verify the pipe server image; installed copy only in an admin-only folder, startup hooks off; refuse when already elevated by the caller; keep the child handle open; one instance, FirstPipeInstance, Identification; refuse a non-admin user before prompting. Folded into the unit.
Commit: HEAD

Verbs elev secrets put|remove|approve|revoke|export|restore|migrate|refresh. Only the installed copy under Program Files in an admin-only folder is run, no dev-folder fallback, with startup hooks disabled in the elevated exe. Verbs refuse to run when already elevated in the caller's process. The elevated window shows action, secret and target and asks to confirm, so a pipe hosted by another process cannot silently feed values. Pipe: helper verifies the server process image is the installed tray, keeps the handle open, one instance, FirstPipeInstance, Identification level, timeout, size cap; tray checks client PID. Values never in argv, environment or files. Non-admin user (over-the-shoulder UAC) is detected before prompting and refused. Failing tests first.

### Unit 5: Secrets tab and view model
Status: done
Review: model=sonnet prompt=a3d025404b7c
Whole-plan Sonnet review: repo- and audit-derived strings pass SecretPromptText.Clean; refuse a non-admin user before prompting; the tray keeps the helper process handle open and checks the client PID. Migrate deletes the plaintext entry from the unelevated tray.
Commit: HEAD

Tray tab and SecretsViewModel following IndexerViewModel: names, mode, allowlist entries with approval status, recent audit lines; add or replace (password box), remove, rotate, revoke, approve, export, restore, migrate, refresh. Repo- and audit-derived strings pass SecretPromptText.Clean. Strings from resources. View model tests first, including no canary left in view model text.

### Unit 6: Broker secret-use request and caller
Status: done
Review: model=sonnet prompt=14bfccf70f4b
Whole-plan Sonnet review: verify the prompt pipe server is the installed tray; no stdin template or working directory in the request; deny cut fields; hold the executable from pin to launch; heartbeat on its own task; audit IO errors; reject reparse points in user secrets; scanner inside the runner before the cut, in a small project. Folded into the unit.
Commit: HEAD

New request kind running SecretUseRunner. The request carries no stdin template and no working directory (neither is bound to the approval); stdin delivery sends the value alone. The asker verifies the prompt pipe server is the installed tray. Any use whose displayed field would be cut is denied; the prompt shows the full executable path and warns when it is user-writable. A deny-write handle is held from pin to process creation. The broker heartbeat runs on its own task so a prompt does not look like a dead broker. IOException and UnauthorizedAccessException are audited. User-secrets reads reject reparse points. SecretScanner moves to a small project with no Roslyn or SQLite and scans output inside the runner before the 64 KiB cut. The broker reopens the vault per request and refreshes the index after a use. Client verb and MCP tool, listed in docs/ide-bridge.md and mcp-tools.md. Failing tests first with a canary. Recorded as not done: passphrase-sealed secrets cannot be used through the broker; same-user code injection into the tray can still answer a prompt.

### Unit 7: Move the elevation manifest into .aidevhelpers
Status: done
Review: model=sonnet prompt=e18dda946dac
Whole-plan Sonnet review: the installed broker reads only the old path, so reinstall with the move; also ApprovalCommands, AllowlistVerifier, build-package, build-installer (create the folder, keep sms-uninstall), tool text, tests, e2e; repos ignoring .aidevhelpers/ must unignore elevated.json. Folded into the unit.
Commit: f57196b1

User decision 2026-12-23: .elevated.json becomes .aidevhelpers/elevated.json. One path constant for every reader and writer (RequestHandler, Allowlist.PinsFor, AllowlistVerifier, ApprovalCommands, RunHost, InstallToolFiles, SetupStepBase, RepoOpenService), build-package.ps1, build-installer.ps1 (create the folder first; do not overwrite the other manifest or drop sms-uninstall), package.elevated.json target, tool text, docs, SKILL.md, tests and the e2e script; .gitignore negation. No fallback to the old path. The installed broker reads only the old path, so this unit ends with the person reinstalling the broker and rerunning setup tools; check projects.json for other registered repos to move. Failing test first: the new path is read, the old one ignored.

### Unit 8: Close out
Status: done
Review: model=sonnet prompt=401657698713
Whole-plan Sonnet review: the elevated 9c tests and the TPM gate never ran; run or record them before calling secret use usable. Recorded as not run.
Commit: HEAD

README, SKILL.md, SelfTest updates; lite gate; run or record the never-run elevated 9c tests and the TPM gate before calling secret use usable; note what is unverified (memory-dump scan, live tray). Update the parent plan's unit 13 status. Commit, push the branch, merge into local wip.

## Not verified (2026-12-23)

- Secrets tab, its administrator prompt, the value pipe to the installed tray and a real secret_run: not run live.
- Elevated DeElevatedLauncher tests and scripts/gate-tpm.ps1: not run. Do both before relying on secret use.
- Memory-dump canary scan: not feasible, not done.
- Install verified 2026-12-23: files, broker, tools, aidev-db and machine PATH.
