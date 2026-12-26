# Two logon settings: tray at logon and broker at logon
State: draft

## Units

### Unit 1: Tray-at-logon setting store
Status: pending

Stores one per-user setting, TrayAtLogon, under HKCU\Software\AiDevHelpers. Absent means on, so current users keep the tray at logon.
- [ ] Write a failing test: absent value reads as on; Disable writes off; Enable writes on (fake registry key).
- [ ] Implement the store next to RunAtLogin; keep the Run key write in step with it.
- [ ] Migrate: an existing Run value without the new key reads as on.

### Unit 2: Service watchdog obeys the tray setting
Status: pending

The service watchdog starts the tray for a session only when that user's TrayAtLogon is on, read from HKU\<sid>.
- [ ] Write a failing test: TrayWatchdogCore does not launch the tray for a session whose setting is off (fake setting reader).
- [ ] Implement the reader using the session SID already used by StoreQuitGate; a missing or unreadable value counts as on.
- [ ] Test: a session with the setting on is still launched, and an unreadable value does not stop launches.

### Unit 3: Broker-at-logon setting store
Status: pending

Stores BrokerAtLogon under HKCU\Software\AiDevHelpers. Absent means off, so the broker starts on first use only by default.
- [ ] Write a failing test: absent reads as off; Enable and Disable round-trip (fake key).
- [ ] Implement the store.
- [ ] Replace the run-at-login gate in TrayEntry (commit f3c766dd) with BrokerAtLogon; test that the watchdog asks nothing when it is off.

### Unit 4: Services page: two toggles
Status: pending

The Services page shows two toggles with separate labels: Start tray at logon, and Start elevation broker at logon.
- [ ] Write a failing test: the page exposes both toggles and each writes its own setting.
- [ ] Add the two toggles and their strings to Strings.resx; keep the existing run-at-login label for the tray toggle.
- [ ] Run the XAML localization test.

### Unit 5: Verify on an installed build
Status: pending

Check both settings on a real logon.
- [ ] Lite gate on each unit commit; full gate only before a PR.
- [ ] Install from wip (one UAC); check the tray and broker prompts with each setting on and off.
