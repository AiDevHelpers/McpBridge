# Two logon settings: tray at logon and broker at logon
State: draft
Change: The Run key is not a logon starter (installer deletes it) and no UI toggle exists. Both settings move to HKCU Software\AiDevHelpers; Run-key code is removed. Decisions: broker prompts once per logon by default and a broker crash shows a toast; with tray-at-logon off the Services page warns; a tray the user started by hand is still relaunched after a crash.
Change: Decisions: a logon-started broker has no idle exit; the crash toast moves to a follow-up plan. Review fixes folded in: the broker gate moves to BrokerAtLogon in unit 1 so nothing is inert; a tray started by hand is still relaunched after a crash; "once" means once per logon, with a persisted marker; the Services Start button bypasses the decline cooldown; per-session exception handling in the service.
Change: Decisions: the broker prompts once per tray process start, with no persisted markers; while BrokerAtLogon is on, every broker start skips the idle exit (the broker reads the setting at start). A tray started by hand is relaunched after a crash only while the service runs; a service restart with the setting off loses that (documented). Review fixes folded in: the plan header no longer mentions a toast; an unloaded HKU hive reports unreadable and retries; the broker watchdog is one-shot, with no 60-second retry.

## Units

### Unit 1: Logon settings store, shared by tray and service
Status: pending

Two per-user values under HKCU\Software\AiDevHelpers: TrayAtLogon (absent = on) and BrokerAtLogon (absent = off). A shared contract holds the path, names, DWORD 0/1 encoding and parsing; wrong-type and junk values count as the default. A hive that is not loaded reports 'unreadable', which the service retries on the next tick.
- [ ] Write failing tests with a fake registry root: absent, wrong type, junk, round trip for both values, an unloaded hive reported as unreadable, and the service reading TrayAtLogon through an injected HKU\<sid> root.
- [ ] Implement the shared contract and store.
- [ ] Switch the broker gate in TrayEntry.cs:97 to BrokerAtLogon in this unit, with its two gate tests ported, so no commit leaves the gate inert or always on.
- [ ] Remove RunAtLogin, IRunKey, RegistryRunKey and their uses (TrayApp.cs:118, the ServicesViewModel uninstall branch, RunAtLoginTests, ServicesViewModelTests). The installer keeps deleting the old Run value.

### Unit 2: Service watchdog obeys TrayAtLogon
Status: pending

With TrayAtLogon off, the service does not launch the tray at logon. It still kills a hung tray. A tray that crashes is relaunched only while the service runs; a service restart with the setting off loses that relaunch until the next logon (documented trade-off).
- [ ] Write failing tests: off blocks the logon launch; off still kills a stale tray; a tray the watchdog started, then crashed, with the setting off is relaunched while the service runs; a tray started by hand is not launched by the service when off.
- [ ] Gate only the logon launch condition (TrayWatchdog.cs:96). Read the setting on each tick, so a change applies within 10 s.
- [ ] Catch exceptions per session in Tick (GetUserSid can throw), so one bad session does not stop the others; test with two sessions, one of which throws.
- [ ] Log each launch and skip with its reason.

### Unit 3: Broker at logon: once per tray start, no idle exit
Status: pending

With BrokerAtLogon on, the tray prompts once per tray process start, not per logon. A decline, a Stop or a broker exit does not prompt again in that tray process. The Services Start button always works and bypasses the decline cooldown. While BrokerAtLogon is on, every broker start skips the 30-minute idle exit (logon, Services, on-demand). The crash toast is a follow-up plan.
- [ ] Write failing tests: off gives no prompt; on prompts once per tray start; off then on mid-session gives no prompt until the next tray start; Stop does not re-prompt; the Start button bypasses the cooldown; a broker with the setting on does not idle-exit, and one with it off does.
- [ ] Make BrokerWatchdog one-shot: it does not retry a silent broker every 60 s. Replace the tests Each_tick_checks..., A_silent_broker_is_retried... and Turning_run_at_login_on... accordingly.
- [ ] The broker reads BrokerAtLogon at start and skips the idle exit when it is on; test with and without.
- [ ] Share one BrokerSession between the watchdog and the Services page (TrayEntry.cs:96, TrayApp.cs:126); add BrokerSessionTests for the cooldown bypass.
- [ ] Log each prompt, skip and idle decision with its reason.

### Unit 4: Services page: two checkboxes
Status: pending

Two checkboxes, Start tray at logon and Start elevation broker at logon, with strings in Strings.resx. When TrayAtLogon is off and BrokerAtLogon is on, the page shows a warning: the broker prompts only when the tray starts by hand. A change to BrokerAtLogon applies at the next tray start.
- [ ] Write failing tests: the view model exposes both settings, each writes its own value, Refresh raises both properties, and the warning covers all four combinations.
- [ ] Add both checkboxes, their strings, code-behind handlers and the warning. Catch a registry write failure, show it on the status line and re-read the value; test that case.
- [ ] Add a XAML/StatusWindow test for both controls: initial state and click. Run resx_check for the new strings.

### Unit 5: Verify on an installed build
Status: pending

Each unit gets the lite gate and a merge into local wip. Install from wip (one UAC) after all units are in. The user signs out and logs on for each case; I check the process list and logs against the expected line for each case.
- [ ] Lite gate on each unit commit; full gate only before a PR.
- [ ] Case A, tray on and broker on: one tray and one UAC prompt at logon.
- [ ] Case B, tray off and broker on: the warning shows, no tray at logon, no prompt until the tray starts.
- [ ] Case C, tray on and broker off: tray at logon, no prompt.
- [ ] Case D, both off: nothing starts at logon.
- [ ] Decline, then kill the tray: no re-prompt in the same tray process.
- [ ] Broker with the setting on, idle 30 minutes: still running.
- [ ] A staged update with the setting off: the tray comes back.
- [ ] Upgrade with no values: tray on, broker off. A second user gets their own values.
