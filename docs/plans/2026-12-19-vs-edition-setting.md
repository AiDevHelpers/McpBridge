# Choose Visual Studio normal or Insiders, global and per repo
State: implementing
Change: Review findings and the user's answers: fall back to the other installed edition when the chosen one is missing; global value in the tray's config (outside ~/.claude); repo overrides in <repo root>\.aidevhelpers; the tray has no open-solution path, so the sentence about it is removed.
Change: Second review and the user's answers: repo overrides, including preferredIde and eventFilter, move to <repo root>\.aidevhelpers\settings.json (committed; a tray write changes that file's hash, so the repo's allow-all approval must be re-granted, and this is accepted); global value in %ProgramData%\AiDevHelpers, written through the service pipe so the LocalSystem service sees it; brokered launch receives the resolved edition as an argument.
Branch: feat/vs-edition-setting
Worktree: F:\source\McpBridge-wt\vs-edition-setting

## Units

### Unit 1: Failing tests for edition resolution
Status: in progress
Review: model=sonnet prompt=0f3784d367c5
Second Sonnet review (read-only). Common works for both projects (MCP.Core and Tray reference it). src/Common/tests exists: "add to", not new. Select maps Normal to null correctly. Fallback needs a result record with FellBack; Find returns a string today. Two Insiders installs: highest version wins (already true).

Write the failing tests first and record the red run. EditionResolver in src/Common (add to the existing src/Common/tests). Order: repo value in <repo root>\.aidevhelpers\settings.json (key visualStudioEdition), then the global value in %ProgramData%\AiDevHelpers\settings.json, then Normal. Values: Normal (newest stable install) or Insiders (prerelease install), case-insensitive. Normal maps to null in DevenvLauncher.Select, which is unchanged. Unknown or non-string values fall back to Normal with a warning. Tests: repo over global over default; each value; lowercase; a number; two Insiders installs (highest version wins); chosen edition missing falls back to the other install and reports that it fell back (Find returns a result record with a FellBack flag, not a bare string). Files: src/MCP/Core/tests/Services/DevenvLauncherTests.cs.

### Unit 2: Store the global and repo values
Status: done
Review: model=sonnet prompt=0f3784d367c5
Second Sonnet review. RepoSettingsFile.FindRepoRootFromFolder already walks up to .git (worktrees covered); RepoSettings.FindRepoRoot and IdeSolutionOpener.TryBrokerLaunchAsync duplicate it. Repo file is committed: each tray write changes its hash and the allow-all approval (AllowAllStore.cs:85-101) — accepted by user. TraySettings.Write drops unknown keys today; must read-modify-write. Global ProgramData write must go through the service pipe (user cannot write ProgramData). Service runs as LocalSystem.
Commit: 592120cf

Repo: move preferredIde and eventFilter, and add visualStudioEdition, to <repo root>\.aidevhelpers\settings.json through RepoConfig (keep unknown keys). Reuse RepoSettingsFile.FindRepoRootFromFolder for the repo root; remove the duplicates in RepoSettings.FindRepoRoot and IdeSolutionOpener.TryBrokerLaunchAsync. Existing .claude\aidevhelpers.json values are read as a fallback once, then the new file is written. Global: %ProgramData%\AiDevHelpers\settings.json, read by EditionResolver. The tray writes it through the service pipe (as policy.json is written), not directly, because the user cannot write ProgramData. TraySettings.Write must keep unknown keys (today it writes only startup). Green on unit 1 tests.

### Unit 3: Tray UI control
Status: pending
Review: model=sonnet prompt=6b71ee099f53
Sonnet review. Global write needs a named service-pipe message and handler; the plan only says "as policy.json is written". Per-repo writes change the committed settings.json hash and invalidate the repo's allow-all approval: warn before saving. Show the effective value under Follow global, and whether the chosen edition is installed. Say what happens when RecentRepos is empty or a repo is missing. Test the write path, not only the view model. Needs answers: should the repo picker accept any folder or only RecentRepos; is the approval-invalidation warning wanted?

Global: a Visual Studio edition control in the tray Settings window (Normal or Insiders), written through the service pipe. Per repo: an edition control for a repo chosen from RecentRepos (All and Add exist), with a Follow global choice; written to that repo's .aidevhelpers\settings.json. Strings in src/Tray/Tray/src/Resources/Strings.resx. Test the view model logic; check the window opens. The startup write handler (TrayApp.cs:175) keeps the edition key.

### Unit 4: Launchers use the resolved edition
Status: pending
Review: model=sonnet prompt=79db2f64cfa7
Sonnet review. Too big for one unit: split the brokered path (blocked on the open-solution.ps1 contract) into its own unit. No tests are written first, which breaks the TDD rule: add failing tests for the wait-loop edition filter and for the OpenAsync no-reuse case. Filter on the edition Find returned, not the setting, since fallback can launch a different edition. .slnx support is scope creep unless justified here. Needs answers: the open-solution.ps1 contract (argument name and format); for a user-chosen edition whose other-edition instance already has the solution open, reuse it or open another.

DevenvLauncher.Open and Find take the resolved edition; ISolutionLauncher.LaunchDevenv and its fakes in IdeSolutionOpenerTests change too. IdeInstanceLifecycle.LaunchAsync uses the resolved edition when the tool gives none, and its reuse check uses it. The wait loops (IdeInstanceLifecycle :109-112, IdeSolutionOpener :131) must not return an instance of the other edition as started: filter by exe path, using ExecutablePathOf (now private in IdeInstanceLifecycle :231) moved to a shared place. IdeSolutionOpener.OpenAsync (:97-101) does not reuse an instance of another edition. IDELauncherService.LaunchVisualStudio (:208-211) uses the resolved edition and accepts .slnx (FindSolutionFile :281 is *.sln only); its reuse check (:46) also checks the edition. Brokered path: TryBrokerLaunchAsync (IdeSolutionOpener :28-46) passes the resolved edition as an extra argument to the repo's .aidevhelpers\open-solution.ps1. That script is not in this repo; add it only after the user confirms the script's contract. Full MCP Core and IdeHelpers test projects green.

### Unit 5: Live check (needs you)
Status: pending
Review: model=sonnet prompt=cc023e27e15a
Sonnet review. Reasonable, but needs concrete pass criteria per case, not only a list. Name what the user must do: install both editions; approve allow-all through UAC. Put the steps in a script so the run repeats. Add cases: repo file with an invalid or unknown-type value; global value written through the service pipe by a non-admin tray (riskiest piece). Move the allow-all re-grant from cases to setup. Needs answers: are both editions installed on the test machine; is the elevated case run in this session.

Both editions installed. Paths: ide_open_solution (IdeSolutionOpener), ide_launch_instance (IdeInstanceLifecycle), and the brokered path with an approved allow-all script. Cases: none open; the other edition already has the solution open; a repo override beats the global value; a missing edition falls back and says so; the repo's allow-all approval needs re-granting after the settings.json change.
