# Two logon settings: tray at logon and broker at logon
State: draft
Change: The Run key is not a logon starter (installer deletes it) and no UI toggle exists. Both settings move to HKCU Software\AiDevHelpers; Run-key code is removed. Decisions: broker prompts once per logon by default and a broker crash shows a toast; with tray-at-logon off the Services page warns; a tray the user started by hand is still relaunched after a crash.
Change: Decisions: a logon-started broker has no idle exit; the crash toast moves to a follow-up plan. Review fixes folded in: the broker gate moves to BrokerAtLogon in unit 1 so nothing is inert; a tray started by hand is still relaunched after a crash; "once" means once per logon, with a persisted marker; the Services Start button bypasses the decline cooldown; per-session exception handling in the service.
Change: Decisions: the broker prompts once per tray process start, with no persisted markers; while BrokerAtLogon is on, every broker start skips the idle exit (the broker reads the setting at start). A tray started by hand is relaunched after a crash only while the service runs; a service restart with the setting off loses that (documented). Review fixes folded in: the plan header no longer mentions a toast; an unloaded HKU hive reports unreadable and retries; the broker watchdog is one-shot, with no 60-second retry.
Change: Current decisions, replacing earlier text. Tray at logon: TrayAtLogon in HKCU (absent = on). Broker at logon: BrokerAtLogon in HKLM (absent = off), written only by an elevated, pinned script with a UAC prompt; no HKCU value. The broker prompts once per tray process start, with no persisted markers. While BrokerAtLogon is on, every broker start skips the idle exit. No toast in this plan (a follow-up plan). A staged update with the setting off leaves no tray until the next logon (documented). Decline, then kill the tray: the relaunched tray prompts once more.

## Units

### Unit 1: Logon settings store, shared by tray, service and broker
Status: pending

TrayAtLogon: HKCU\Software\AiDevHelpers, absent = on. BrokerAtLogon: HKLM\SOFTWARE\AiDevHelpers, absent = off. A shared contract (put it where the broker can reference it) holds the paths, names, DWORD 0/1 encoding and parsing; wrong-type and junk values count as the default. A hive not loaded yet reports 'unreadable', and the service retries on the next tick.
- [ ] Write failing tests with fake registry roots: absent, wrong type, junk, round trip, an unloaded HKU hive, and the broker reading BrokerAtLogon through the contract.
- [ ] Implement the contract and the store.
- [ ] Switch the broker gate in TrayEntry.cs:97 to BrokerAtLogon in this unit, with its gate tests ported, so no commit leaves the gate inert or always on.
- [ ] Remove RunAtLogin, IRunKey, RegistryRunKey and their uses (TrayApp.cs:118, the ServicesViewModel uninstall branch, RunAtLoginTests, ServicesViewModelTests). The installer keeps deleting the old Run value.
- [ ] Decide uninstall: remove both values (state it in service-uninstall.ps1 and a test).

### Unit 2: Elevated write for BrokerAtLogon
Status: pending

Only an elevated step writes HKLM. A new script, pinned by SHA-256 as the repo requires, sets or clears BrokerAtLogon. The tray runs it through scripthelper, so the user approves it with one UAC prompt.
- [ ] Write failing tests: the script refuses a value other than 0 or 1; the script refuses to run when its hash does not match the pin; a non-admin run is refused.
- [ ] Add scripts/set-broker-at-logon.ps1 with its pin file, and add it to .aidevhelpers/elevated.json.
- [ ] Ask the user to approve it with scripthelper approve --approved-in-chat before the first use.

### Unit 3: Service watchdog obeys TrayAtLogon
Status: pending

With TrayAtLogon off, the service does not launch the tray at logon. It still kills a hung tray. A tray that crashes is relaunched only while the service runs, which needs a per-session 'tray seen running' flag, so a hand-started tray that crashes is also relaunched; a service restart with the setting off loses that relaunch until the next logon (documented).
- [ ] Write failing tests: off blocks the logon launch; off still kills a hung tray; a tray the watchdog started, then crashed, with the setting off is relaunched while the service runs; a hand-started tray that crashes is relaunched while the service runs; a hung tray is killed and relaunched with the setting off.
- [ ] Add the per-session 'tray seen running' flag. Gate only the logon launch condition (TrayWatchdog.cs:96). Read the setting each tick, so a change applies within 10 s.
- [ ] Catch exceptions per session in Tick, so one bad session does not stop the others; test with two sessions, one of which throws.
- [ ] Log each launch and skip with its reason.

### Unit 4: Broker at logon: once per tray start, no idle exit
Status: pending

With BrokerAtLogon on, the tray prompts once per tray process start. A decline, a Stop or a broker exit does not prompt again in that tray process. A killed tray relaunches and prompts once more. The Services Start button always works and bypasses the decline cooldown. While BrokerAtLogon is on, every broker start skips the 30-minute idle exit, using TimeSpan.MaxValue or an explicit flag, chosen in a function outside broker/Program.cs. Services Start runs its prompt on a background thread.
- [ ] Write failing tests: off gives no prompt; on prompts once per tray start; a Stop does not re-prompt; a killed tray prompts once more on relaunch; the Start button bypasses the cooldown and runs off the UI thread; a broker with the setting on does not idle-exit, and one with it off does.
- [ ] Make BrokerWatchdog one-shot and remove the dead members (GaveUp, Interval). Replace the tests Each_tick_checks..., A_silent_broker_is_retried... and Turning_run_at_login_on... accordingly.
- [ ] Give BrokerSession an explicit bypass for the Start button, with BrokerSessionTests for the bypass and for Start while the logon prompt is pending.
- [ ] Share one BrokerSession between the watchdog and the Services page (TrayEntry.cs:96, TrayApp.cs:126).
- [ ] Log each prompt, skip and idle decision with its reason.

### Unit 5: Services page: two checkboxes
Status: pending

Two checkboxes, Start tray at logon (TrayAtLogon, written directly) and Start elevation broker at logon (BrokerAtLogon, written through the elevated script, so it asks for UAC). Strings in Strings.resx. When TrayAtLogon is off and BrokerAtLogon is on, the page shows a warning: the broker prompts only when the tray starts by hand. A change to BrokerAtLogon applies at the next tray start; a running broker keeps its current idle mode until its next start.
- [ ] Write failing tests: the view model exposes both settings, each writes its own value, Refresh raises both properties, and the warning covers all four combinations.
- [ ] Add both checkboxes, their strings, code-behind handlers and the warning. Catch a write failure (including a declined UAC), show it on the status line and re-read the value; test that case.
- [ ] Add a XAML/StatusWindow test for both controls: initial state and click. Run resx_check for the new strings.

### Unit 6: Verify on an installed build
Status: pending

Each unit gets the lite gate and a merge into local wip. Install from wip (one UAC) after all units are in. The user signs out and logs on for each case; I check the process list and logs against the expected line for each case.
- [ ] Lite gate on each unit commit; full gate only before a PR.
- [ ] Case A, tray on and broker on: one tray and one UAC prompt at logon.
- [ ] Case B, tray off and broker on: the warning shows, no tray at logon, no prompt until the tray starts.
- [ ] Case C, tray on and broker off: tray at logon, no prompt.
- [ ] Case D, both off: nothing starts at logon.
- [ ] Decline, then kill the tray: the relaunched tray prompts once more.
- [ ] Broker with the setting on, idle 30 minutes: still running.
- [ ] A staged update with the setting off: no tray until the next logon (expected).
- [ ] Upgrade with no values: tray on, broker off. A second user gets their own tray setting; BrokerAtLogon is machine-wide, documented.
