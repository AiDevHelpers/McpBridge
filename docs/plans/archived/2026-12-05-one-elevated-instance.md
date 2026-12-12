# One elevated instance: fewer UAC prompts

Status: proposed, 2026-12-05. Found during unit 11b (`docs/plans/2026-11-27-tray-consolidated.md`): installing, staging an update and uninstalling took many separate prompts and refusals.

## What happened

The broker (`scripthelper-broker.exe`) already runs elevated for the session and runs approved scripts (archived plan `2026-11-23-elevated-terminal-and-repo-config.md`, units 3 and 4). The prompts that remained:

1. A new worktree path (`F:\source\McpBridge-wt\wip`) was not registered. `register` relaunches the exe elevated: one UAC.
2. Each script needed `approve`: one UAC each (service-install, dev-update-stage, service-uninstall).
3. `run_elevated_script` and `script_run` refused with "not registered" or "approval declined" before the registration existed; the message did not say what to run, and its terminal hint (`elev terminals setup`) names an exe that no longer exists (`scripthelper`).
4. `scripts/gate-tpm.ps1` raises its own UAC with `Start-Process -Verb RunAs`, outside the broker, and reports a pass when the prompt is cancelled.
5. `dev-update-stage.ps1` was missing from `.elevated.json` (fixed in a24d3dd).

## Decisions (user, 2026-12-05)

- A worktree of a registered repo inherits its registration and script approvals (same git common dir). A changed script hash still asks again.
- `register` and `approve` go through the running broker as signed requests, after the person's yes in chat. No new UAC while the broker runs.
- `gate-tpm.ps1` runs through the broker like the other scripts.

## Units

Each unit: failing test first, lite gate, commit, merge to `wip`, push.

1. **gate-tpm through the broker, and no false pass.** List `scripts/gate-tpm.ps1` in `.elevated.json` with its pin and drop its own `Start-Process -Verb RunAs`; it runs as the elevated process. `gate_run` and the script exit non-zero when the elevated run did not happen. Tests: a cancelled or refused run fails the step; the script's pin still blocks a changed file.
2. **Worktree inherits registration.** In `ProjectRegistry`, resolve a folder to its git common dir (the main checkout's `.git`); a folder whose common dir matches a registered project counts as registered, and `ApprovalStore` approvals keyed by script path and fingerprint apply to the same relative path in the worktree. Tests: worktree of a registered repo is registered; an unrelated clone is not; a changed fingerprint asks again; a submodule folder does not inherit.
3. **register and approve as broker requests.** New request kinds on the queue (`register`, `approve`), signed with the same approval signer as `allow-all`, accepted only with the chat approval flag, answered by the broker without a new UAC. When no broker runs they fall back to the current elevated relaunch. Tests: with a broker, no relaunch is made; without one, the old path runs; an unsigned or unflagged request is refused; a forged queue file is ignored.
4. **Approve all manifest scripts in one step.** `approve <repo> --all` approves every script in `.elevated.json` in one request, after one yes in chat that lists the scripts. Tests: lists each script; changed scripts are named; one request, one signature.
5. **Clear refusals.** Refusal text from `run_elevated_script`, `script_run` and `scripthelper` says the exact command (`scripthelper register <repo> --approved-in-chat`, `approve ... --all`) and no longer names `elev terminals setup`. Terminal registration stays optional and is not required for scripts. Tests: message names the command for each refusal reason.
6. **Docs and self test.** `src/ScriptHelper/README.md`, `src/ScriptHelper/SelfTest.md` (one prompt for register, run, approve, uninstall in a fresh worktree), the repo `CLAUDE.md` dogfood line, and `docs/ide-bridge.md` where it describes the prompts.

## Done when

In a fresh worktree of a registered repo: no UAC for register or approve, one yes in chat listing the scripts, then service install, update stage, uninstall and gate-tpm run with no further prompt while the broker runs. The broker's own first start is the one UAC.

## Risks

- Inheriting by git common dir means a clone that shares the same `.git` (a worktree) is trusted as the original. A worktree can hold different script contents, so approvals bind the fingerprint, never the path alone.
- Broker-side `register` widens what a queue request can do. It needs the signer, the chat flag, and the broker's owner check; the review before unit 3 must check that an unelevated process of the same user cannot queue one.
- `gate-tpm` running in the broker means the Tpm tests run under the broker's token; confirm they pass there (they passed from a plain elevated shell today).

## Open

- Whether `approve --all` also needs to show script diffs when a script changed since its last approval.

## Review findings (Sonnet, read-only, 2026-12-05)

- **Units 2 and 3 are held for the user.** (1) The broker queue folder gives the owner Modify rights, and the broker trusts the folder SID alone (`RequesterFolders.cs:30-37`, `RequestQueue.cs:93-110`), so a signed `register` or `approve` request would let any unelevated process of the same user register a folder and approve its own script. The signer lives inside the broker, so a client cannot sign, and `--approved-in-chat` is only a CLI flag. Today the UAC prompt is the barrier. Chat consent needs a channel the agent cannot write (a broker-owned prompt, or a nonce shown only to the person). (2) Inheriting by git common dir breaks the approval binding (ProjectId, root path, allowlist hash, version: `ApprovalStore.cs:107-115`), and a forged `.git` file can point at a registered repo. Safe form: the broker resolves `git rev-parse --git-common-dir`, requires the registered root's `.git/worktrees/<n>/gitdir` to point back at the candidate and the same owner SID, resolves reparse points first, and binds approvals per worktree root and allowlist hash.
- **Unit 1.** The broker runs a staged copy, so `$PSScriptRoot` in `gate-tpm.ps1` is the stage folder: add a `-Root *` arg and list the pin under `pins`; raise the 5-minute timeout and 64 KB output cap for this script; drop the non-elevated branch (no shim); repin after the edit. The false pass is in the script, not `gate_run`: a cancelled `Start-Process -Verb RunAs` leaves `$process` null and `exit $null` is 0. Fix in the script (`-ErrorAction Stop`, non-zero when no process) and require a test-run summary with a non-zero count.
- **Unit 4.** Reuse `ApproveUnsigned` and `AllowlistVerifier` (`ApprovalCommands.cs:105-125`). Show a diff when a script changed since its approval.
- **Unit 5.** The stale string is `scripthelper terminals setup` in `Strings.resx:132` and `TerminalSessionTools.cs:49`, not `elev`. `RunFlow.Classify` matches refusal text by substring (`RunFlow.cs:39-60`), so change the text and the classifier together, with `RunFlowTests.cs:63-124`.
- **Missing:** audit-log entries for broker-side register and approve; revoke of an inherited approval. The "fall back to the current elevated relaunch" line in unit 3 is a compat path: ask before keeping it.

## Order after the review

1, 5 first (no design question). 4 after 3. 2 and 3 wait for the user's answers on consent and inheritance.

## Decisions after the review (user, 2026-12-05)

- **Unit 3 is dropped.** `register` and `approve` keep their UAC prompt (the barrier against a same-user process); no broker requests for them, so no fallback question remains.
- **Unit 4 stays, one UAC for the whole manifest.** `approve <repo> --all` approves every script in `.elevated.json` in one elevated step after one yes in chat that lists the scripts and shows a diff for any script changed since its last approval. Reuses `ApproveUnsigned` and `AllowlistVerifier`.
- **Unit 2 stays as the broker-verified form.** The broker resolves `git rev-parse --git-common-dir`, requires the registered root's `.git/worktrees/<n>/gitdir` to point back at the candidate and the same owner SID, resolves reparse points first, and binds approvals per worktree root and allowlist hash. A forged `.git` file, a changed `.elevated.json`, a submodule, and a junction are each refused (tests). A worktree still needs its first approval of a changed script.
- **Done when (revised):** in a fresh worktree of a registered repo there is no register step; one UAC covers `approve --all`; `gate-tpm` runs through the broker with no extra prompt.

## Status

- U1 gate-tpm: done. Red run recorded (5 of 5 failed); `Resolve-GateExit` + `-Root`, manifest entry, repinned; live run through the broker passed 6 of 6 with no prompt after the one approve. Timeout and output cap not changed (run takes 25 s).
- U2 worktree inherit: done as auto-registration only (broker, files only, own project id, approvals not shared). Red run: compile failure on FindOrAdopt; 11 tests green.
- U3: dropped
- U4 approve-all: done as `approve-all <repo> --approved-in-chat` (verb + SetupCli, one UAC). Red run: 3 of 4 failed. Not run live: the installed broker is the old build.
- U5 refusal text: done. `RunStepHint` gives the exact command when a setup step did not finish; the `elev terminals setup` hint was only in the older installed server (repo already says `scripthelper terminals setup`).
- U6 docs: done (README, SelfTest, CLAUDE.md). Not verified live: worktree adoption and approve-all against a running new broker; two ScriptHelper tests (`LaunchScriptScannerTests.AScriptNamedTwice_IsReportedOnce`, `ProcessScriptRunnerTests...timed_out`, `DeElevatedLauncherTests.LargeOutputComesBackWhole`, `ProcessVisibleRunnerTests.TheWrapper_BindsNamedParameters...`) fail under full-suite load and pass alone.
