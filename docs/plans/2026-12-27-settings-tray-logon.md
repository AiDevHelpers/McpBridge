# Tray at sign-in as a Settings dropdown option
State: implementing
Branch: feat/settings-tray-logon
Worktree: F:\source\McpBridge-wt\settings-tray-logon

## Units

### Unit 1: Startup mode gets an at-sign-in value
Status: pending

- [ ] Red: TraySettings round-trips a new StartupMode.SignIn (stored as "signin") and an unknown name still reads as Open.
- [ ] Red: a file with startup "signin" reads back as SignIn; Write(SignIn) then Read gives SignIn.
- [ ] Green: add StartupMode.SignIn to TraySettings.cs (Name and Parse), keep Open, Minimized and Tray unchanged.
- [ ] Files: src/Tray/Tray/src/TraySettings.cs, src/Tray/Tray/tests/TraySettingsTests.cs.
- [ ] Done: all TraySettings tests pass and the existing ones are untouched.

### Unit 2: Dropdown offers the sign-in option and writes the logon value
Status: pending

- [ ] Red: choosing SignIn in the Settings dropdown writes TrayAtLogon = 1 for the signed-in user (HKU, no prompt); choosing Open, Minimized or Tray writes TrayAtLogon = 0.
- [ ] Red: a SignIn choice also records startup "signin" in the tray settings file.
- [ ] Green: add a StartupBox item StartSignIn (Tag SignIn) in StatusWindow.xaml.cs; on change, write the startup mode and the TrayAtLogon value through LogonSettings.WriteTrayAtLogon.
- [ ] Green: add the StartSignIn resource string to src/Tray/Tray/src/Resources/Strings.resx (text: "At sign-in (hidden in the tray)").
- [ ] Assumption to confirm at review: with SignIn selected, a manual start of the tray behaves like Tray mode (hidden).
- [ ] Files: src/Tray/Tray/src/StatusWindow.xaml.cs, src/Tray/Tray/src/Resources/Strings.resx, src/Tray/Tray/tests/ (new test file for the dropdown mapping).
- [ ] Done: the dropdown shows four choices, and the logon value follows the choice.

### Unit 3: Remove the Services page tray box
Status: pending

- [ ] Red: ServicesViewModel no longer exposes TrayAtLogonChecked or SetTrayAtLogon; the BrokerAtLogon members still work.
- [ ] Green: remove TrayAtLogonBox and its Click handler from src/Tray/Tray/src/StatusWindow.xaml and StatusWindow.xaml.cs; remove TrayAtLogonChecked, TrayAtLogonLabel and SetTrayAtLogon from ServicesViewModel.cs; remove the TrayAtLogonLabel string.
- [ ] Keep LogonToggles.Tray() and the sign-in warning: it still reads TrayAtLogon for the warning text.
- [ ] Files: src/Tray/Tray/src/StatusWindow.xaml, src/Tray/Tray/src/StatusWindow.xaml.cs, src/Tray/Tray/src/ServicesViewModel.cs, src/Tray/Tray/src/Resources/Strings.resx, src/Tray/Tray/tests/LogonTogglesTests.cs.
- [ ] Done: no Services-page tray box remains, the tests pass, and resx_check reports no unused keys.
