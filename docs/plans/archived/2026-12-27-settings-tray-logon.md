# Tray at sign-in as a Settings dropdown option
State: archived
Change: Sonnet review found: dropdown initial value must follow TrayAtLogon (unset = At sign-in and hidden; 0 or 1 = saved mode); SignIn must minimize to tray; the warning must refresh after a dropdown write; the apply logic must be testable and null-SID safe; loading must not write TrayAtLogon; BrokerAtLogonNeedsTray wording and the LogonToggles doc comment must change. User decisions: manual start stays hidden with At sign-in selected.
Change: Unit 2 review (high): InitialChoice cannot tell absent from 1 because LogonSettings.TrayAtLogon maps both to On; the effective mode must drive both SetMode and the show/hide switch in TrayApp; the dropdown needs its SignIn item before it is wired. User decisions: the saved-mode vs TrayAtLogon mismatch is not handled specially (dev build, clean installs write both values together, so no migration code); with TrayAtLogon unset, the dropdown starts on At sign-in and the tray starts hidden; manual start stays hidden with At sign-in selected.
Change: Unit 4 review: the At sign-in item already exists (unit 3), so drop the item steps; SetMode has no registry seam, so the load-order guard becomes a manual check; empty SID must be handled (IsNullOrEmpty); the Services box needs a refresh method; failure handling and write order (file first, then registry) must be specified and tested; tests must seed 1 and assert the stored 0 and file contents.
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

### Unit 2: Pure rules for the dropdown: first value, hidden mode, show at start
Status: done
Review: model=sonnet prompt=ae198efeccac
[high] "add LogonFlag Unset" breaks TrayWatchdog (setting != On) and ServicesViewModel (== On) -- fix: leave LogonFlag and TrayAtLogon unchanged; add LogonSettings.TrayAtLogonRead(registry, sid) returning LogonRead (null SID gives Unreadable), expose it on LogonToggles. [high] No test covers the real read -- fix: tests TrayAtLogonReadReportsAbsent, ...ReportsWrongType, ...ReportsDword0And1, ...ReportsUnreadable, ...NullSidIsUnreadableWithoutReadingRegistry, ...ReadsHkuSidSoftwareAiDevHelpersTrayAtLogon (the fake must return WrongType and Unreadable). [medium] Files list wrong: LogonSettings.cs is src/Common/src/Logon/LogonSettings.cs; list both files and the read test file. [medium] Null SID belongs on the read, not InitialChoice; InitialChoice takes Unreadable only. [medium] Tests must cover all four saved modes: InitialChoiceUnsetIsSignIn (Absent and WrongType), InitialChoiceDwordKeepsSaved (0 and 1), InitialChoiceUnreadableKeepsSaved. [low] DWORD other than 0 or 1 keeps the saved mode: InitialChoiceOtherDwordKeepsSaved (value 2). [low] Explicit case for each of the four modes plus EveryStartupModeHasShowAndHideExpectation using Enum.GetValues<StartupMode>().
Commit: 80295b22

- [ ] Red: InitialChoice with the tray value unset (absent, or a wrong-typed value) gives SignIn for every saved mode.
- [ ] Red: InitialChoice with the tray value 0 or 1 gives the saved mode (Open, Minimized, Tray or SignIn), so absent and 1 differ for saved Open.
- [ ] Red: an unreadable tray value or a null SID gives the saved mode.
- [ ] Red: IsHiddenOnMinimize is true for Tray and SignIn, false for Open and Minimized.
- [ ] Red: IsShownAtStart is true for Open and Minimized, false for Tray and SignIn.
- [ ] Green: add LogonFlag Unset (or pass LogonRead) from LogonSettings.TrayAtLogon so absent is distinct from 1; add the file to Files.
- [ ] Green: add DropdownRules in src/Tray/Tray/src/DropdownRules.cs with InitialChoice, IsHiddenOnMinimize and IsShownAtStart.
- [ ] Files: src/Tray/Tray/src/DropdownRules.cs (new), src/Tray/Tray/src/LogonSettings.cs or LogonToggles.cs, src/Tray/Tray/tests/DropdownRulesTests.cs (new).
- [ ] Done: all rule tests pass; the new rules are not yet used by the app.

### Unit 3: Effective start mode drives the window and the minimize behaviour
Status: done
Review: model=sonnet prompt=0d6ecdad3a33
[high] Red bullets 2 and 3 already pass (DropdownRules covers them); replace with tests on a pure seam StartupPlan.For(saved, LogonRead) returning Mode and Show (Normal, Minimized, Hidden); TrayApp calls it once, passes plan.Mode to SetMode and switches on plan.Show. [high] Add StartupPlanTests: UnsetAndSavedOpenPlansSignInHidden; UnsetAndSavedMinimizedPlansSignInHidden (Absent and WrongType); SavedSignInWithTrayZeroStaysSignInHidden; SavedOpenWithTrayOnePlansOpenShown; SavedMinimizedPlansShownMinimized; SavedTrayPlansHidden; UnreadableKeepsSaved. [high] The dropdown has no SignIn item until unit 4: move the StartSignIn item and its Strings.resx text into unit 3 (unit 4 keeps apply and write); add StatusWindow.xaml.cs and Strings.resx to the files. [medium] Add LogonToggles.TrayRead() returning LogonRead; hold the LogonToggles instance in a local in TrayApp; test TrayRead reports Absent (not On), and Unreadable for a null SID; add LogonToggles.cs to files. [medium] Minimize-handler wiring (StatusWindow ~288) is manual-only; say so. [medium] Manual checks: value absent + saved open: no window at start, dropdown reads At sign-in, left-click opens it, minimize hides; value 1 + saved open: window shows. Build and install from wip before the check. [low] SetMode raises SelectionChanged; the order (SetMode before StartupChanged is subscribed) must stay so the effective mode is never saved on load. [low] Between units 3 and 4, with the value unset, picking Open saves "open" but the next start is still At sign-in until unit 4 writes TrayAtLogon; expected.
Commit: ce37d10c

- [ ] Red: the effective start mode is computed once from the saved mode and the tray value via DropdownRules, and the same value is used for SetMode and the show/hide switch in TrayApp.cs.
- [ ] Red: with the tray value unset and saved Open, the window starts hidden (effective SignIn).
- [ ] Red: a saved SignIn with the tray value 0 still starts as SignIn (no mismatch handling, per the user decision).
- [ ] Green: TrayApp.cs uses the effective mode for SetMode and the switch; StatusWindow.xaml.cs minimize uses DropdownRules.IsHiddenOnMinimize.
- [ ] Manual check: saved "signin", minimize, the window hides.
- [ ] Files: src/Tray/Tray/src/TrayApp.cs, src/Tray/Tray/src/StatusWindow.xaml.cs, src/Tray/Tray/tests/DropdownRulesTests.cs.
- [ ] Done: tests pass and the manual check is recorded.

### Unit 4: Startup choice applies the file and the logon value
Status: done
Review: model=sonnet prompt=aae4db56bb1f
[high] Services checkbox stale after a dropdown change: TrayAtLogonChecked is OneWay, notified only by SetTrayAtLogon; add a ServicesViewModel method raising TrayAtLogonChecked and BrokerAtLogonWarningText, a red test for it, and add ServicesViewModel.cs to Files. [high] StatusWindow.xaml.cs only raises StartupChanged; call StartupChoice.Apply only from the TrayApp subscriber and drop StatusWindow.xaml.cs from the Green step. [medium] Unwritable-path test: seed TrayAtLogon and assert it is unchanged and no Write was called; use one try (file, then registry), not two. [medium] Throwing-registry test as a Theory over IOException, UnauthorizedAccessException and SecurityException. [medium] Red bullet for SetTray with "" returns false and writes nothing (today it throws ArgumentException). [medium] Create one LogonToggles in TrayApp before ServicesViewModel and share it with the startup path. [low] Any non-success result is traced and notified; the result carries the exception message for the trace. [low] Manual checks: each dropdown mode (registry value and Services checkbox), and after restart the dropdown shows the chosen mode.
Commit: 859ecd26

- [ ] Red: StartupChoice.Apply(SignIn) writes startup "signin" to the settings file and TrayAtLogon 1 under the SID; the test seeds 0 first and asserts the stored value changes.
- [ ] Red: StartupChoice.Apply(Open), (Minimized) and (Tray) each seed 1, then assert TrayAtLogon 0 and the matching startup name in the file.
- [ ] Red: a null SID and an empty SID each write the settings file, return a no-SID result, and do not throw.
- [ ] Red: a throwing fake registry returns a failure result (caught IOException, UnauthorizedAccessException, SecurityException), and the settings file already holds the new mode (file is written first).
- [ ] Red: an unwritable settings path returns a failure result without throwing.
- [ ] Green: add StartupChoice.Apply(mode, settingsPath, LogonToggles toggles): write the file first, then LogonToggles.SetTray; catch the three exception types around both writes.
- [ ] Green: LogonToggles.SetTray uses string.IsNullOrEmpty.
- [ ] Green: StatusWindow.xaml.cs and TrayApp.cs StartupChanged call StartupChoice.Apply with the logon instance held at TrayApp.cs (the one built for StartupPlan); a failure is traced and shows a tray notification (new resx string StartupSaveFailed).
- [ ] Files: src/Tray/Tray/src/StartupChoice.cs (new), src/Tray/Tray/src/LogonToggles.cs, src/Tray/Tray/src/TrayApp.cs, src/Tray/Tray/src/Resources/Strings.resx, src/Tray/Tray/tests/StartupChoiceTests.cs (new), src/Tray/Tray/tests/LogonTogglesTests.cs.
- [ ] Manual check (not unit-tested): load with the saved mode does not change TrayAtLogon (the subscribe order in TrayApp stays SetMode before StartupChanged).
- [ ] Done: all new unit tests pass.

### Unit 5: Services box and warning refresh after an apply
Status: done
Review: model=sonnet prompt=1c97fa51e2ff
[high] The Services box stops following the view model after its first click: StatusWindow.xaml:132 binds IsChecked OneWay, but TrayAtLogon_Click (StatusWindow.xaml.cs:94) assigns box.IsChecked, which replaces the binding. Fix: box.SetCurrentValue(ToggleButton.IsCheckedProperty, _services.TrayAtLogonChecked) in that path (or UpdateTarget), and make the refresh update the box. [medium] Manual check: click the box, then pick each mode. SignIn checks the box and clears the warning. Open, Minimized, Tray unchecks it and, for an admin with BrokerAtLogon on, shows the warning. [medium] Call NotifyTrayChanged after every Apply, not only on success: Apply writes the file first, so failure can leave a partly saved state; the refresh only re-reads the stored value. [low] Assert both names with a PropertyChanged recorder and Assert.Contains in LogonTogglesTests. [low] The TrayApp call has no automated test; the manual check covers the wiring. [low] Say "the Services checkbox state and the warning text", not "the Services box text". QUESTION: none. The reverse direction (box to dropdown) is answered by unit 6, which removes the box.
Commit: HEAD

- [ ] Red: ServicesViewModel.NotifyTrayChanged raises PropertyChanged for TrayAtLogonChecked and BrokerAtLogonWarningText.
- [ ] Green: add NotifyTrayChanged; call it from TrayApp after StartupChoice.Apply succeeds. Do not reuse SetTrayAtLogon (it refuses while IsBusy).
- [ ] Files: src/Tray/Tray/src/ServicesViewModel.cs, src/Tray/Tray/src/TrayApp.cs, src/Tray/Tray/tests/LogonTogglesTests.cs.
- [ ] Done: the test passes and the Services box text updates after a dropdown change (manual check).

### Unit 6: Remove the Services page tray box and reword its text
Status: done
Review: model=sonnet prompt=1e7435da8781
[high] NotifyTrayChangedRaisesTheCheckboxAndTheWarning asserts TrayAtLogonChecked, which this unit removes: rename to NotifyTrayChangedRaisesTheWarning and drop that assert. [high] NotifyTrayChanged still raises TrayAtLogonChecked: keep the method and its TrayApp call (the warning needs them), remove that one notification, and update its doc comment. [medium] Reword BrokerAtLogonNeedsTray with {0} and use Strings.Format("BrokerAtLogonNeedsTray", Strings.Get("StartSignIn")) in BrokerAtLogonWarningText, so the option text is not copied. [medium] Red test: seed BrokerAtLogon=1 and TrayAtLogon=0 as admin; assert the warning contains Strings.Get("StartSignIn") and neither "{0}" nor the old label text. Name the Settings tab and the "When the tray starts" group after checking them in the XAML. [low] Delete TrayAtLogonIsCheckedWhenTheValueIsAbsent and UncheckingTrayAtLogonWritesZeroUnderTheUsersSid outright: StartupChoiceTests covers writing 0 and 1 under the SID, and NoWarningWhenTheTrayStartsAtLogon covers the absent value. [low] LogonToggles.cs line 6: say TrayAtLogon is set by the start dropdown and only read by the Services warning. [low] Manual check: the Services page shows no tray box; with BrokerAtLogon on (admin), a non-sign-in mode shows the warning and At sign-in clears it. QUESTION: none.
Commit: HEAD

- [ ] Red: BrokerAtLogonNeedsTray text points to the Settings dropdown option (test: it names the option by its resource value, not the removed label).
- [ ] Green: remove TrayAtLogonBox and its Click handler from src/Tray/Tray/src/StatusWindow.xaml and StatusWindow.xaml.cs; remove TrayAtLogonChecked, TrayAtLogonLabel and SetTrayAtLogon from ServicesViewModel.cs; remove the TrayAtLogonLabel string; reword BrokerAtLogonNeedsTray in Strings.resx.
- [ ] Delete TrayAtLogonIsCheckedWhenTheValueIsAbsent and UncheckingTrayAtLogonWritesZeroUnderTheUsersSid in src/Tray/Tray/tests/LogonTogglesTests.cs once unit 4 covers the same behaviour.
- [ ] Update the doc comment at src/Tray/Tray/src/LogonToggles.cs line 6.
- [ ] Done: no Services-page tray box remains, the tests pass, and resx_check reports no unused keys.
