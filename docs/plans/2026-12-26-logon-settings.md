# Two logon settings: tray at logon and broker at logon
State: draft
Change: The Run key is not a logon starter (installer deletes it) and no UI toggle exists. Both settings move to HKCU Software\AiDevHelpers; Run-key code is removed. Decisions: broker prompts once per logon by default and a broker crash shows a toast; with tray-at-logon off the Services page warns; a tray the user started by hand is still relaunched after a crash.
Change: Decisions: a logon-started broker has no idle exit; the crash toast moves to a follow-up plan. Review fixes folded in: the broker gate moves to BrokerAtLogon in unit 1 so nothing is inert; a tray started by hand is still relaunched after a crash; "once" means once per logon, with a persisted marker; the Services Start button bypasses the decline cooldown; per-session exception handling in the service.
Change: Decisions: the broker prompts once per tray process start, with no persisted markers; while BrokerAtLogon is on, every broker start skips the idle exit (the broker reads the setting at start). A tray started by hand is relaunched after a crash only while the service runs; a service restart with the setting off loses that (documented). Review fixes folded in: the plan header no longer mentions a toast; an unloaded HKU hive reports unreadable and retries; the broker watchdog is one-shot, with no 60-second retry.
Change: Current decisions, replacing earlier text. Tray at logon: TrayAtLogon in HKCU (absent = on). Broker at logon: BrokerAtLogon in HKLM (absent = off), written only by an elevated, pinned script with a UAC prompt; no HKCU value. The broker prompts once per tray process start, with no persisted markers. While BrokerAtLogon is on, every broker start skips the idle exit. No toast in this plan (a follow-up plan). A staged update with the setting off leaves no tray until the next logon (documented). Decline, then kill the tray: the relaunched tray prompts once more.
Change: Current decisions only. Tray at logon: TrayAtLogon, HKCU, absent = on. Broker at logon: BrokerAtLogon, HKLM, absent = off, written only by an elevated pinned script run through a direct UAC launch (not scripthelper run). The logon prompt applies only to admin accounts. The broker prompts once per tray process start, with no persisted markers. While BrokerAtLogon is on, every broker start skips the idle exit. A crashed tray is relaunched only while the service runs. No toast (follow-up plan). Review findings folded in: shared contract in Common; uninstall removes both values only on a real uninstall; packaging and repins covered; Quit and per-session error handling; one-shot broker watchdog; defined Start and Restart behavior; test coverage for the Services page and install cases.

## Units

### Unit 1: Logon settings contract and store
Status: pending

Shared contract in the Common project, so the tray, service and broker reference it. TrayAtLogon: HKCU\Software\AiDevHelpers, absent = on. BrokerAtLogon: HKLM\SOFTWARE\AiDevHelpers, absent = off. Wrong-type and junk values count as the default. The service reads TrayAtLogon at HKU\<SID> from UserSession.GetUserSid; a null SID or a hive that is not loaded reports 'unreadable'.
- [ ] Write failing tests with fake registry roots: absent, wrong type, junk, round trip, a null SID, an unloaded hive reported as unreadable.
- [ ] Implement the contract and the store in Common.
- [ ] Switch the broker gate in TrayEntry.cs:97 to BrokerAtLogon here, with its gate tests ported, so no commit leaves the gate inert or always on.
- [ ] Remove RunAtLogin, IRunKey, RegistryRunKey and their uses (TrayApp.cs:118, the ServicesViewModel uninstall branch, RunAtLoginTests, ServicesViewModelTests). The installer keeps deleting the old Run value.
- [ ] Uninstall removes both values only on a real uninstall (the uninstall switch or the Inno uninstall path), not on reinstall, since service-reinstall.ps1 calls service-uninstall.ps1. Test that a reinstall keeps them. Repin service-uninstall.sha256 and re-approve it. Other users' TrayAtLogon values remain (documented).

### Unit 2: Elevated write for BrokerAtLogon
Status: pending

scripts/set-broker-at-logon.ps1, pinned by SHA-256. The tray runs it through UacScriptRunner with a direct runas launch, the same way stop-broker runs. It does not go through scripthelper run, so no already-running broker can skip the prompt.
- [ ] Write failing tests: a value other than 0 or 1 is refused before the admin check, so the test runs unelevated; a hash that does not match the pin is refused; the write status strings are its own, not the reinstall strings.
- [ ] Add the script and its pin. Add it to .aidevhelpers/elevated.json, to scripts/build-package.ps1 ($elevated), and check scripts/build-installer.ps1:30 so the installed tray ships it. Add a PackageScripts constant and PackageScriptsTests.
- [ ] Ask the user to approve it: AskUserQuestion naming the exact scripthelper approve command and the script, before the first use.
- [ ] Offer the BrokerAtLogon toggle only to admin accounts; standard users see it disabled with the reason.

### Unit 3: Service watchdog obeys TrayAtLogon
Status: pending

With TrayAtLogon off, the service does not launch the tray at logon. It still kills a hung tray. A crashed tray is relaunched only while the service runs. The service keeps a per-session 'tray seen running' flag in memory: it clears at logoff, and a Quit still wins over it. A service restart clears the flag (documented).
- [ ] Write failing tests: off blocks the logon launch; off still kills a hung tray; a tray the watchdog started, then crashed, is relaunched while the service runs (on, then off); a hand-started tray that crashes is relaunched while the service runs; a hung tray is killed and relaunched with the setting off; Quit wins over the flag; the flag clears at logoff; two sessions with different settings; an unreadable setting launches nothing that tick and launches once readable; a throwing session does not stop the others.
- [ ] Gate only the logon launch condition (TrayWatchdog.cs:96). Read the setting each tick, so a change applies within 10 s.
- [ ] Catch exceptions per session in Tick.
- [ ] Log each launch and skip with its reason.

### Unit 4: Broker at logon: once per tray start, no idle exit
Status: pending

With BrokerAtLogon on and the tray running as an admin account, the tray prompts once per tray process start. A decline, a Stop or a broker exit does not prompt again in that tray process. A killed tray relaunches and prompts once more. The Services Start and Restart buttons always work and bypass the decline cooldown, on a background thread. While BrokerAtLogon is on, every broker start skips the 30-minute idle exit, chosen in a testable function outside broker/Program.cs using TimeSpan.MaxValue or an explicit flag.
- [ ] Write failing tests: off gives no prompt; on prompts once per tray start; a Stop does not re-prompt; a killed tray prompts once more; a standard account gets no logon prompt; a broker with the setting on does not idle-exit, and one with it off does.
- [ ] Replace BrokerWatchdog's GaveUp and Interval with a one-shot check. Replace all five tests that use them: Each_tick_checks..., A_declined_prompt_stops..., A_silent_broker_is_retried..., With_run_at_login_off..., Turning_run_at_login_on....
- [ ] Give BrokerSession an explicit bypass for Start and Restart. Expected result when Start is clicked while the logon prompt is pending: one shared prompt, and the second click waits for it. Test that no second prompt is queued after a decline.
- [ ] Share one BrokerSession between the watchdog and the Services page (TrayEntry.cs:96, TrayApp.cs:126).
- [ ] Log each prompt, skip and idle decision with its reason.

### Unit 5: Services page: two checkboxes
Status: pending

Start tray at logon (TrayAtLogon, written directly) and Start elevation broker at logon (BrokerAtLogon, through the elevated script). Strings in Strings.resx. When TrayAtLogon is off and BrokerAtLogon is on, the page shows a warning: the broker prompts only when the tray starts by hand. A change to BrokerAtLogon applies at the next tray start, and a running broker keeps its idle mode until its next start.
- [ ] Write failing tests: the view model exposes both settings; each writes its own value; Refresh raises both properties; the warning covers all four combinations.
- [ ] Write the BrokerAtLogon value async with IsBusy, the checkbox disabled meanwhile. Test that a second click starts no second prompt.
- [ ] Show a write failure, including a declined UAC, on the status line and re-read the value; test that case.
- [ ] Add a XAML/StatusWindow test for both controls: initial state and click. Run resx_check for the new strings.

### Unit 6: Verify on an installed build
Status: pending

Each unit gets the lite gate and a merge into local wip. Install from wip (one UAC) after all units are in. The user signs out and logs on for each case; I check the process list and the logs against the expected line for each case.
- [ ] Lite gate on each unit commit; full gate only before a PR.
- [ ] Case A, tray on and broker on, admin account: one tray and one UAC prompt at logon.
- [ ] Case B, tray off and broker on: the warning shows, no tray at logon, no prompt until the tray starts.
- [ ] Case C, tray on and broker off: tray at logon, no prompt.
- [ ] Case D, both off: nothing starts at logon.
- [ ] Decline, then Start: one prompt, no cooldown block.
- [ ] Kill a hand-started tray with the setting off: it relaunches.
- [ ] Uncheck broker-at-logon through its UAC prompt: the value is cleared.
- [ ] Reinstall keeps both settings; uninstall removes them.
- [ ] Broker with the setting on, idle 35 minutes: still running, and the audit log has no 'idle timeout'.
- [ ] A staged update with the setting off: no tray until the next logon (expected).
- [ ] Upgrade with no values: tray on, broker off. A second user gets their own tray setting; BrokerAtLogon is machine-wide (documented).
