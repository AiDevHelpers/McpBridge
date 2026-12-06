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
