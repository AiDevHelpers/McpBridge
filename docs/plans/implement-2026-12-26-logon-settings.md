# Implement: Two logon settings: tray at logon and broker at logon
Plan: docs/plans/2026-12-26-logon-settings.md
Worktree: F:\source\McpBridge-wt\broker-watchdog
Branch: feat/logon-settings

Use the AiDevHelpers MCP tools for every step they cover, in the preferred IDE (ide_get_preferred; when none is stored, the IDE that has the solution open, else Visual Studio).

Build a changed project as soon as no other step or running unit will change it, or a project it uses, before its next test. Build only the changed projects and the test projects they affect, once, then test without building again. Clean and rebuild the solution only when an error blocks the work and a normal build cannot clear it.

## Unit 1: Logon settings contract and store

Shared contract in Common, referenced by the tray, the service and the broker. TrayAtLogon: HKCU\Software\AiDevHelpers, absent = on. BrokerAtLogon: HKLM\SOFTWARE\AiDevHelpers, absent = off. Wrong-type and junk values count as the default. The service reads TrayAtLogon at HKU\<SID> from UserSession.GetUserSid; a null SID or a hive not loaded reports 'unreadable'.
- [ ] Write failing tests with fake registry roots: absent, wrong type, junk, round trip, a null SID, an unloaded hive reported as unreadable.
- [ ] Implement the contract and store in Common.
- [ ] Switch the broker gate in TrayEntry.cs:97 to BrokerAtLogon here, with its gate tests ported, so no commit leaves the gate inert or always on.
- [ ] Remove RunAtLogin, IRunKey, RegistryRunKey and their uses (TrayApp.cs:118, the ServicesViewModel uninstall branch, RunAtLoginTests, ServicesViewModelTests). The installer keeps deleting the old Run value.
- [ ] Removal is a function with an injectable registry root, called only when the explicit switch '-RemoveLogonSettings' is passed. The switch is named in service-uninstall.ps1 and in its manifest entry (args allowed for this one script). The Services page Uninstall and the Inno UninstallRun line pass it. service-reinstall.ps1 does not. Tests: removal with the switch; reinstall without it keeps both values; the removal removes the HKCU value of the elevating account and the HKLM value (documented: other users' TrayAtLogon values remain).
- [ ] Repin service-uninstall.sha256 and re-approve it. Update the Inno UninstallRun line.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 2: Elevated write for BrokerAtLogon

scripts/set-broker-at-logon.ps1, pinned by SHA-256, with a single argument -Value 0 or 1. The tray runs it with a direct runas launch through UacScriptRunner, the way stop-broker runs. It is never run through scripthelper run and never gets approval args: its .aidevhelpers/elevated.json entry lists the pin and no args, so an Allowlist ArgsMatch refuses -Value, and a test asserts that.
- [ ] Write failing tests: a value other than 0 or 1 is refused before the admin check, so it runs unelevated; a pin mismatch is refused; the runner returns its own status strings (not the Reinstall strings); success, failure and a declined UAC are each covered by a seam in UacScriptRunner; the script writes 0 or 1 against a fake root.
- [ ] Add the script and its pin to .aidevhelpers/elevated.json (no args) and to scripts/build-package.ps1 ($elevated). Add it to installer/package.elevated.json as well, since build-installer.ps1:46 copies that manifest over the package's. Add the .ps1 and .sha256 to the package. Add a PackageScripts constant and PackageScriptsTests.
- [ ] The installed copy: script-helper-install.ps1:63-68 approves the installed scripts. Add this script there, repin script-helper-install.sha256, and re-approve script-helper-install.
- [ ] Ask the user to approve the script: AskUserQuestion naming the exact scripthelper approve command and the script, before the first use.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 3: Service watchdog obeys TrayAtLogon

With TrayAtLogon off, the service does not launch the tray at logon. It still kills a hung tray. A tray that crashes is relaunched only while the service runs. The service keeps a per-session 'tray seen running' flag in memory: it clears at logoff, and a Quit still wins over it. A session with the flag set relaunches regardless of the setting. A service restart clears the flag (documented).
- [ ] Write failing tests: off blocks the logon launch; off still kills a hung tray; a tray the watchdog started, then crashed, is relaunched while the service runs (on, then off); a hand-started tray that crashes is relaunched while the service runs; a hung tray is killed and relaunched with the setting off; Quit wins over the flag; the flag clears at logoff; a flagged session relaunches with the setting off; two sessions with different settings; an unreadable setting launches nothing that tick and launches once readable; a throwing session does not stop the others.
- [ ] Gate only the logon launch condition (TrayWatchdog.cs:96). Wire the reader at Program.cs:87. Read the setting each tick, so a change applies within 10 s.
- [ ] Catch exceptions per session in Tick.
- [ ] Log each launch and skip with its reason, only when the reason changes.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 4: Broker at logon: once per tray start, no idle exit

With BrokerAtLogon on and the tray running as an admin account, the tray prompts once per tray process start. A decline, a Stop or a broker exit does not prompt again in that tray process. A killed tray relaunches and prompts once more. A Start already waiting on the logon prompt takes its decline; later Start and Restart clicks bypass the cooldown, on a background thread. While BrokerAtLogon is on, every broker start skips the 30-minute idle exit, chosen in a testable function outside broker/Program.cs using TimeSpan.MaxValue or an explicit flag. The admin check is the deny-only SID check (ElevatedSecretsHelper.cs:60-65) behind an injectable seam, because IsInRole is false in an admin's unelevated tray. Uninstall, through the Services page or the Windows uninstall, writes the broker stop file, so no elevated broker is left running after a real uninstall.
- [ ] Write failing tests: off gives no prompt; on prompts once per tray start; a Stop does not re-prompt; a killed tray prompts once more; a standard account gets no logon prompt (seam); a broker with the setting on does not idle-exit, and one with it off does; a Start waiting on the logon prompt takes its decline; a later Start bypasses the cooldown; the stop file is written on a real uninstall.
- [ ] Replace BrokerWatchdog's GaveUp and Interval with a one-shot check. Replace all five tests that use them: Each_tick_checks..., A_declined_prompt_stops..., A_silent_broker_is_retried..., With_run_at_login_off..., Turning_run_at_login_on....
- [ ] Give BrokerSession an explicit bypass for Start and Restart.
- [ ] Share one BrokerSession between the watchdog and the Services page (TrayEntry.cs:96, TrayApp.cs:126). Document that scripthelper run uses its own BrokerSession in another process (client/Broker.cs:27), so it can raise a second prompt while the logon prompt is pending.
- [ ] Log each prompt, skip and idle decision with its reason.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 5: Services page: two checkboxes

Start tray at logon (TrayAtLogon, written directly) and Start elevation broker at logon (BrokerAtLogon, through the elevated script). Strings in Strings.resx. The BrokerAtLogon checkbox is enabled only for admin accounts. When TrayAtLogon is off and BrokerAtLogon is on, a warning shows for admin accounts: the broker prompts only when the tray starts by hand. Standard accounts get no such warning. A change to BrokerAtLogon applies at the next tray start, and a running broker keeps its idle mode until its next start.
- [ ] Write failing tests: the view model exposes both settings; each writes its own value; Refresh raises both properties; the warning covers all four combinations; the warning is hidden for standard accounts; the BrokerAtLogon checkbox is disabled for standard accounts.
- [ ] Write the BrokerAtLogon value async with IsBusy, the checkbox disabled meanwhile. Test that a second click starts no second prompt.
- [ ] Show a write failure, including a declined UAC, on the status line and re-read the value. A declined UAC leaves the value unchanged; test that case.
- [ ] Add a XAML/StatusWindow test for both controls: initial state and click. Run resx_check for the new strings.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 6: Verify on an installed build

Each unit gets the lite gate and a merge into local wip. Install from wip (one UAC) after all units are in. The user signs out and logs on for each case; I check the process list and the logs against the expected line for each case.
- [ ] Lite gate on each unit commit; full gate only before a PR.
- [ ] Case A, tray on and broker on, admin account: one tray and one UAC prompt at logon.
- [ ] Case B, tray off and broker on: the warning shows, no tray at logon, no prompt until the tray starts.
- [ ] Case C, tray on and broker off: tray at logon, no prompt.
- [ ] Case D, both off: nothing starts at logon.
- [ ] A standard account: no logon prompt; the BrokerAtLogon checkbox is disabled.
- [ ] Decline, then Start: one prompt, no cooldown block. Stop: no re-prompt.
- [ ] scripthelper run of set-broker-at-logon with -Value is refused.
- [ ] Kill a hand-started tray with the setting off: it relaunches.
- [ ] Uncheck broker-at-logon through its UAC prompt: the value is cleared; a declined UAC leaves it set.
- [ ] Reinstall keeps both settings. Uninstall, from the Services page and from Windows, removes them and stops the broker.
- [ ] Broker with the setting on, idle 35 minutes: still running, and the audit log has no 'idle timeout'.
- [ ] A staged update with the setting off: no tray until the next logon (expected).
- [ ] Upgrade with no values: tray on, broker off. A second user gets their own tray setting; BrokerAtLogon is machine-wide (documented).

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.
