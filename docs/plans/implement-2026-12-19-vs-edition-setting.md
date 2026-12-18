# Implement: Choose Visual Studio normal or Insiders, global and per repo
Plan: docs/plans/2026-12-19-vs-edition-setting.md
Worktree: F:\source\McpBridge-wt\vs-edition-setting
Branch: feat/vs-edition-setting

## Unit 1: Failing tests for edition resolution

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Write the failing tests first and record the red run. EditionResolver in src/Common (add to the existing src/Common/tests). Order: repo value in <repo root>\.aidevhelpers\settings.json (key visualStudioEdition), then the global value in %ProgramData%\AiDevHelpers\settings.json, then Normal. Values: Normal (newest stable install) or Insiders (prerelease install), case-insensitive. Normal maps to null in DevenvLauncher.Select, which is unchanged. Unknown or non-string values fall back to Normal with a warning. Tests: repo over global over default; each value; lowercase; a number; two Insiders installs (highest version wins); chosen edition missing falls back to the other install and reports that it fell back (Find returns a result record with a FellBack flag, not a bare string). Files: src/MCP/Core/tests/Services/DevenvLauncherTests.cs.

## Unit 2: Store the global and repo values

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Repo: move preferredIde and eventFilter, and add visualStudioEdition, to <repo root>\.aidevhelpers\settings.json through RepoConfig (keep unknown keys). Reuse RepoSettingsFile.FindRepoRootFromFolder for the repo root; remove the duplicates in RepoSettings.FindRepoRoot and IdeSolutionOpener.TryBrokerLaunchAsync. Existing .claude\aidevhelpers.json values are read as a fallback once, then the new file is written. Global: %ProgramData%\AiDevHelpers\settings.json, read by EditionResolver. The tray writes it through the service pipe (as policy.json is written), not directly, because the user cannot write ProgramData. TraySettings.Write must keep unknown keys (today it writes only startup). Green on unit 1 tests.

## Unit 3: Tray UI control

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Global: a Visual Studio edition control in the tray Settings window (Normal or Insiders), written through the service pipe. Per repo: an edition control for a repo chosen from RecentRepos (All and Add exist), with a Follow global choice; written to that repo's .aidevhelpers\settings.json. Strings in src/Tray/Tray/src/Resources/Strings.resx. Test the view model logic; check the window opens. The startup write handler (TrayApp.cs:175) keeps the edition key.

## Unit 4: Launchers use the resolved edition

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

DevenvLauncher.Open and Find take the resolved edition; ISolutionLauncher.LaunchDevenv and its fakes in IdeSolutionOpenerTests change too. IdeInstanceLifecycle.LaunchAsync uses the resolved edition when the tool gives none, and its reuse check uses it. The wait loops (IdeInstanceLifecycle :109-112, IdeSolutionOpener :131) must not return an instance of the other edition as started: filter by exe path, using ExecutablePathOf (now private in IdeInstanceLifecycle :231) moved to a shared place. IdeSolutionOpener.OpenAsync (:97-101) does not reuse an instance of another edition. IDELauncherService.LaunchVisualStudio (:208-211) uses the resolved edition and accepts .slnx (FindSolutionFile :281 is *.sln only); its reuse check (:46) also checks the edition. Brokered path: TryBrokerLaunchAsync (IdeSolutionOpener :28-46) passes the resolved edition as an extra argument to the repo's .aidevhelpers\open-solution.ps1. That script is not in this repo; add it only after the user confirms the script's contract. Full MCP Core and IdeHelpers test projects green.

## Unit 5: Live check (needs you)

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Both editions installed. Paths: ide_open_solution (IdeSolutionOpener), ide_launch_instance (IdeInstanceLifecycle), and the brokered path with an approved allow-all script. Cases: none open; the other edition already has the solution open; a repo override beats the global value; a missing edition falls back and says so; the repo's allow-all approval needs re-granting after the settings.json change.
