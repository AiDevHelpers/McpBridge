# Implement: Tray at sign-in as a Settings dropdown option
Plan: docs/plans/2026-12-27-settings-tray-logon.md
Worktree: F:\source\McpBridge-wt\settings-tray-logon
Branch: feat/settings-tray-logon

Use the AiDevHelpers MCP tools for every step they cover, in the preferred IDE (ide_get_preferred; when none is stored, the IDE that has the solution open, else Visual Studio).

Build a changed project as soon as no other step or running unit will change it, or a project it uses, before its next test. Build only the changed projects and the test projects they affect, once, then test without building again. Clean and rebuild the solution only when an error blocks the work and a normal build cannot clear it.

## Unit 1: Startup mode gets an at-sign-in value

- [ ] Red: TraySettings round-trips a new StartupMode.SignIn (stored as "signin") and an unknown name still reads as Open.
- [ ] Red: a file with startup "signin" reads back as SignIn; Write(SignIn) then Read gives SignIn.
- [ ] Green: add StartupMode.SignIn to TraySettings.cs (Name and Parse), keep Open, Minimized and Tray unchanged.
- [ ] Files: src/Tray/Tray/src/TraySettings.cs, src/Tray/Tray/tests/TraySettingsTests.cs.
- [ ] Done: all TraySettings tests pass and the existing ones are untouched.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 2: Dropdown offers the sign-in option and writes the logon value

- [ ] Red: choosing SignIn in the Settings dropdown writes TrayAtLogon = 1 for the signed-in user (HKU, no prompt); choosing Open, Minimized or Tray writes TrayAtLogon = 0.
- [ ] Red: a SignIn choice also records startup "signin" in the tray settings file.
- [ ] Green: add a StartupBox item StartSignIn (Tag SignIn) in StatusWindow.xaml.cs; on change, write the startup mode and the TrayAtLogon value through LogonSettings.WriteTrayAtLogon.
- [ ] Green: add the StartSignIn resource string to src/Tray/Tray/src/Resources/Strings.resx (text: "At sign-in (hidden in the tray)").
- [ ] Assumption to confirm at review: with SignIn selected, a manual start of the tray behaves like Tray mode (hidden).
- [ ] Files: src/Tray/Tray/src/StatusWindow.xaml.cs, src/Tray/Tray/src/Resources/Strings.resx, src/Tray/Tray/tests/ (new test file for the dropdown mapping).
- [ ] Done: the dropdown shows four choices, and the logon value follows the choice.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 3: Remove the Services page tray box

- [ ] Red: ServicesViewModel no longer exposes TrayAtLogonChecked or SetTrayAtLogon; the BrokerAtLogon members still work.
- [ ] Green: remove TrayAtLogonBox and its Click handler from src/Tray/Tray/src/StatusWindow.xaml and StatusWindow.xaml.cs; remove TrayAtLogonChecked, TrayAtLogonLabel and SetTrayAtLogon from ServicesViewModel.cs; remove the TrayAtLogonLabel string.
- [ ] Keep LogonToggles.Tray() and the sign-in warning: it still reads TrayAtLogon for the warning text.
- [ ] Files: src/Tray/Tray/src/StatusWindow.xaml, src/Tray/Tray/src/StatusWindow.xaml.cs, src/Tray/Tray/src/ServicesViewModel.cs, src/Tray/Tray/src/Resources/Strings.resx, src/Tray/Tray/tests/LogonTogglesTests.cs.
- [ ] Done: no Services-page tray box remains, the tests pass, and resx_check reports no unused keys.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.
