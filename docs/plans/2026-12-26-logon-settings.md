# Two logon settings: tray at logon and broker at logon
State: draft
Change: The Run key is not a logon starter (installer deletes it) and no UI toggle exists. Both settings move to HKCU Software\AiDevHelpers; Run-key code is removed. Decisions: broker prompts once per logon by default and a broker crash shows a toast; with tray-at-logon off the Services page warns; a tray the user started by hand is still relaunched after a crash.

## Units

### Unit 1: Logon settings store, shared by tray and service
Status: pending

Two per-user values under HKCU\Software\AiDevHelpers: TrayAtLogon (absent = on) and BrokerAtLogon (absent = off). A shared contract holds the path, names, DWORD 0/1 encoding and parsing; wrong-type and junk values count as the default.
- [ ] Write failing tests with a fake registry root: absent, wrong type, junk, and round trip for both values.
- [ ] Implement the shared contract and store; the service reads TrayAtLogon through HKU\<sid>.
- [ ] Remove RunAtLogin, IRunKey, RegistryRunKey and their uses (TrayApp.cs:118, TrayEntry.cs:97, ServicesViewModel uninstall branch, RunAtLoginTests, ServicesViewModelTests). The installer keeps deleting the old Run value.

### Unit 2: Service watchdog obeys TrayAtLogon
Status: pending

With TrayAtLogon off, the service does not launch the tray at logon. It still kills a hung tray and still relaunches a tray it started that crashed.
- [ ] Write failing tests: off blocks the logon launch; off still kills a stale tray; off still relaunches a crashed tray the watchdog started.
- [ ] Gate only the logon launch condition (TrayWatchdog.cs:96). Read the setting on each tick, so a change applies within 10 s.
- [ ] Catch reader exceptions and treat them as on; test with a throwing SID resolver across two sessions, so one bad session does not stop the others.
- [ ] Test the real reader against an injected HKU root.

### Unit 3: Broker-at-logon gate and crash toast
Status: pending

Replaces the run-at-login gate from f3c766dd. With BrokerAtLogon on, the tray prompts once per tray start. A decline, a Stop or a broker exit does not prompt again until the next logon. A broker crash shows a toast and does not prompt.
- [ ] Write failing tests: off gives no prompt; on prompts once; off then on mid-session gives no prompt; Stop suppresses a re-prompt; a crash shows a toast and no prompt.
- [ ] Read BrokerAtLogon once at tray start (BrokerWatchdog currently polls the gate).
- [ ] Share one BrokerSession between the watchdog and the Services page (TrayEntry.cs:96, TrayApp.cs:126).
- [ ] Extract a factory that takes the store, and test the wiring with it.

### Unit 4: Services page: two checkboxes
Status: pending

Two checkboxes, Start tray at logon and Start elevation broker at logon, with strings in Strings.resx. When TrayAtLogon is off and BrokerAtLogon is on, the page shows a warning: the broker then starts on first use only.
- [ ] Write failing tests: the view model exposes both settings, each writes its own value, and Refresh raises both properties.
- [ ] Add both checkboxes, their strings and code-behind handlers, and the warning.
- [ ] Add a XAML/StatusWindow test for both controls: initial state and click.

### Unit 5: Verify on an installed build
Status: pending

Each unit gets the lite gate and a merge into local wip. Install from wip (one UAC). The user signs out and logs on for each case; I check the process list and logs.
- [ ] Lite gate on each unit commit; full gate only before a PR.
- [ ] Case A, tray on and broker on: one tray and one UAC prompt at logon.
- [ ] Case B, tray off and broker on: the warning shows, no tray at logon, no prompt until the tray starts.
- [ ] Case C, tray on and broker off: tray at logon, no prompt.
- [ ] Case D, both off: nothing starts at logon.
- [ ] Upgrade with no values: tray on, broker off. Check a second user gets their own values.
