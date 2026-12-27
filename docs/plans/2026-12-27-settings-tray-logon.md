# Tray at sign-in as a Settings dropdown option
State: implementing
Change: Sonnet review found: dropdown initial value must follow TrayAtLogon (unset = At sign-in and hidden; 0 or 1 = saved mode); SignIn must minimize to tray; the warning must refresh after a dropdown write; the apply logic must be testable and null-SID safe; loading must not write TrayAtLogon; BrokerAtLogonNeedsTray wording and the LogonToggles doc comment must change. User decisions: manual start stays hidden with At sign-in selected.
Branch: feat/settings-tray-logon
Worktree: F:\source\McpBridge-wt\settings-tray-logon

## Units

### Unit 1: Startup mode gets an at-sign-in value
Status: done
Review: model=sonnet prompt=57d5338e5109
[low] Earlier review: "unknown name still reads as Open" already passes and is not a red test; fixed by keeping only the literal-string and hand-written-file red tests. [low] Name has a "_ => open" fallback that could hide a missing SignIn arm; fixed by the explicit-arm requirement and the literal-string test.
Commit: eec4ba9b

- [ ] Red: Write(SignIn) stores the literal "signin" in the startup key of the settings file.
- [ ] Red: a hand-written {"startup":"signin"} file reads back as StartupMode.SignIn.
- [ ] Green: add StartupMode.SignIn to src/Tray/Tray/src/TraySettings.cs (Name and Parse); Name must have an explicit SignIn arm, not only the fallback.
- [ ] Files: src/Tray/Tray/src/TraySettings.cs, src/Tray/Tray/tests/TraySettingsTests.cs.
- [ ] Done: the two red tests pass, and the existing TraySettings tests are untouched.

### Unit 2: Pure rules for the dropdown: first value, hidden mode, minimize
Status: pending

- [ ] Red: with TrayAtLogon unset, the dropdown starts on SignIn whatever the saved mode is; with TrayAtLogon 0 or 1, it shows the saved mode (Open, Minimized or Tray). Test each saved mode with absent, 0 and 1.
- [ ] Red: IsHiddenOnMinimize is true for Tray and SignIn, false for Open and Minimized.
- [ ] Green: add a pure class DropdownRules in src/Tray/Tray/src/DropdownRules.cs with InitialChoice(StartupMode saved, LogonFlag tray) and IsHiddenOnMinimize(StartupMode).
- [ ] Green: StatusWindow.xaml.cs minimize check (line 288) uses IsHiddenOnMinimize instead of Mode == Tray.
- [ ] Files: src/Tray/Tray/src/DropdownRules.cs (new), src/Tray/Tray/src/StatusWindow.xaml.cs, src/Tray/Tray/tests/DropdownRulesTests.cs (new).
- [ ] Done: the rule tests pass and minimize hides for SignIn.

### Unit 3: Dropdown choice applies the logon value, null-SID safe, no write on load
Status: pending

- [ ] Red: ApplyChoice(SignIn) writes startup "signin" and TrayAtLogon 1 for the signed-in SID; ApplyChoice(Open, Minimized or Tray) writes TrayAtLogon 0. Seed 0 first and assert the stored value changes to 1 for SignIn.
- [ ] Red: ApplyChoice with a null or empty SID writes the settings file and returns a no-SID result without throwing.
- [ ] Red: a registry write failure is caught and returned as a failure result, not thrown.
- [ ] Red: loading the saved mode (SetMode) does not touch TrayAtLogon.
- [ ] Green: add StartupChoice.Apply(mode, settingsPath, LogonToggles toggles) returning a result record; it uses LogonToggles.SetTray, which already handles a null SID.
- [ ] Green: StartupChanged in src/Tray/Tray/src/TrayApp.cs calls StartupChoice.Apply; StatusWindow.xaml.cs keeps SetMode before the handler is subscribed (state this in a comment).
- [ ] Files: src/Tray/Tray/src/StartupChoice.cs (new), src/Tray/Tray/src/TrayApp.cs, src/Tray/Tray/src/StatusWindow.xaml.cs, src/Tray/Tray/src/Resources/Strings.resx (StartSignIn text "At sign-in (hidden in the tray)"; error text), src/Tray/Tray/tests/StartupChoiceTests.cs (new).
- [ ] Done: all new tests pass and loading does not write the registry.

### Unit 4: Warning refreshes after a dropdown write
Status: pending

- [ ] Red: after StartupChoice.Apply changes the tray value, ServicesViewModel raises PropertyChanged for BrokerAtLogonWarningText and its text flips when the tray value flips.
- [ ] Green: add ServicesViewModel.NotifyTrayChanged() that raises PropertyChanged for TrayAtLogonChecked and BrokerAtLogonWarningText; call it from the dropdown path in TrayApp.cs.
- [ ] Files: src/Tray/Tray/src/ServicesViewModel.cs, src/Tray/Tray/src/TrayApp.cs, src/Tray/Tray/tests/LogonTogglesTests.cs.
- [ ] Done: the warning text updates with the dropdown and the test passes.

### Unit 5: Remove the Services page tray box and reword its text
Status: pending

- [ ] Red: BrokerAtLogonNeedsTray text points to the Settings dropdown option (test: it names the tray option by its resource value, not the removed label).
- [ ] Green: remove TrayAtLogonBox and its Click handler from src/Tray/Tray/src/StatusWindow.xaml and StatusWindow.xaml.cs; remove TrayAtLogonChecked, TrayAtLogonLabel and SetTrayAtLogon from ServicesViewModel.cs; remove the TrayAtLogonLabel string; reword BrokerAtLogonNeedsTray in Strings.resx.
- [ ] Delete TrayAtLogonIsCheckedWhenTheValueIsAbsent and UncheckingTrayAtLogonWritesZeroUnderTheUsersSid in src/Tray/Tray/tests/LogonTogglesTests.cs only after unit 2 and 4 cover the same behaviour.
- [ ] Update the doc comment at src/Tray/Tray/src/LogonToggles.cs line 6 (no longer the Services page's two settings).
- [ ] Keep LogonToggles.Tray() and the sign-in warning.
- [ ] Done: no Services-page tray box remains, the tests pass, and resx_check reports no unused keys.
