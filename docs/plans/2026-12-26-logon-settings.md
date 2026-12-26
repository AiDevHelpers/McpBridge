# Two logon settings: tray at logon and broker at logon
State: draft
Change: The Run key is not a logon starter (installer deletes it) and no UI toggle exists. Both settings move to HKCU Software\AiDevHelpers; Run-key code is removed. Decisions: broker prompts once per logon by default and a broker crash shows a toast; with tray-at-logon off the Services page warns; a tray the user started by hand is still relaunched after a crash.
Change: Decisions: a logon-started broker has no idle exit; the crash toast moves to a follow-up plan. Review fixes folded in: the broker gate moves to BrokerAtLogon in unit 1 so nothing is inert; a tray started by hand is still relaunched after a crash; "once" means once per logon, with a persisted marker; the Services Start button bypasses the decline cooldown; per-session exception handling in the service.

## Units

### Unit 1: Logon settings store, shared by tray and service
Status: pending

Two per-user values under HKCU\Software\AiDevHelpers: TrayAtLogon (absent = on) and BrokerAtLogon (absent = off). A shared contract holds the path, names, DWORD 0/1 encoding and parsing; wrong-type and junk values count as the default.
- [ ] Write failing tests with a fake registry root: absent, wrong type, junk, round trip for both values, and the service reading TrayAtLogon through an injected HKU\<sid> root.
- [ ] Implement the shared contract and store.
- [ ] Switch the broker gate in TrayEntry.cs:97 to BrokerAtLogon in this unit, with its two gate tests ported, so no commit leaves the gate inert or always on.
- [ ] Remove RunAtLogin, IRunKey, RegistryRunKey and their uses (TrayApp.cs:118, the ServicesViewModel uninstall branch, RunAtLoginTests, ServicesViewModelTests). The installer keeps deleting the old Run value.

### Unit 2: Service watchdog obeys TrayAtLogon
Status: pending

With TrayAtLogon off, the service does not launch the tray at logon. It still kills a hung tray. It still relaunches a tray that crashed, including one the user started by hand.
- [ ] Write failing tests: off blocks the logon launch; off still kills a stale tray; a tray started by hand with off, then crashed, is relaunched; the same after a new core instance (simulated service restart); the same with TrayHold held and released.
- [ ] Persist a per-logon 'tray was running' marker, so a service restart does not lose it.
- [ ] Gate only the logon launch condition (TrayWatchdog.cs:96). Read the setting on each tick, so a change applies within 10 s.
- [ ] Catch exceptions per session in Tick (GetUserSid can throw), so one bad session does not stop the others; test with two sessions, one of which throws.

### Unit 3: Broker at logon: once per logon, no idle exit
Status: pending

With BrokerAtLogon on, the tray prompts once per logon. A decline, a Stop or a broker exit does not prompt again until the next logon. The Services Start button always works and bypasses the decline cooldown. A broker started at logon has no idle exit. The crash toast is out of scope (a follow-up plan).
- [ ] Write failing tests: off gives no prompt; on prompts once per logon; off then on mid-session gives no prompt; a second watchdog instance in the same logon does not prompt again; Stop does not re-prompt; the Start button bypasses the cooldown.
- [ ] Persist the once-per-logon marker (a logon id in HKCU) so a tray restart in the same logon does not prompt again.
- [ ] Read BrokerAtLogon once at tray start (BrokerWatchdog currently polls the gate); keep one BrokerSession shared with the Services page (TrayEntry.cs:96, TrayApp.cs:126).
- [ ] Add a broker argument for a logon start that turns off the idle exit; test the broker with and without it.
- [ ] Extract a factory that takes the store, and test the wiring with it.

### Unit 4: Services page: two checkboxes
Status: pending

Two checkboxes, Start tray at logon and Start elevation broker at logon, with strings in Strings.resx. When TrayAtLogon is off and BrokerAtLogon is on, the page shows a warning: the broker then starts on first use only.
- [ ] Write failing tests: the view model exposes both settings, each writes its own value, Refresh raises both properties, and the warning covers all four combinations.
- [ ] Add both checkboxes, their strings, code-behind handlers and the warning. Catch a registry write failure, show it on the status line and re-read the value.
- [ ] Add a XAML/StatusWindow test for both controls: initial state and click. Run resx_check for the new strings.

### Unit 5: Verify on an installed build
Status: pending

Each unit gets the lite gate and a merge into local wip. Install from wip (one UAC) after all units are in. The user signs out and logs on for each case; I check the process list and logs against the expected line for each case.
- [ ] Lite gate on each unit commit; full gate only before a PR.
- [ ] Case A, tray on and broker on: one tray and one UAC prompt at logon.
- [ ] Case B, tray off and broker on: the warning shows, no tray at logon, no prompt until the tray starts.
- [ ] Case C, tray on and broker off: tray at logon, no prompt.
- [ ] Case D, both off: nothing starts at logon.
- [ ] Decline, then kill the tray: no re-prompt in the same logon.
- [ ] A hand-started tray with the setting off, then killed: relaunched.
- [ ] A staged update with the setting off: the tray comes back.
- [ ] Upgrade with no values: tray on, broker off. A second user gets their own values.
