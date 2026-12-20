# Choose Visual Studio normal or Insiders, global and per repo
State: implementing
Change: Review findings and the user's answers: fall back to the other installed edition when the chosen one is missing; global value in the tray's config (outside ~/.claude); repo overrides in <repo root>\.aidevhelpers; the tray has no open-solution path, so the sentence about it is removed.
Change: Second review and the user's answers: repo overrides, including preferredIde and eventFilter, move to <repo root>\.aidevhelpers\settings.json (committed; a tray write changes that file's hash, so the repo's allow-all approval must be re-granted, and this is accepted); global value in %ProgramData%\AiDevHelpers, written through the service pipe so the LocalSystem service sees it; brokered launch receives the resolved edition as an argument.
Change: Apply the answers to the open questions and the review findings: RecentRepos only for the repo picker; warn before saving a per-repo edition that allow-all must be re-granted; open-solution.ps1 takes -Edition Normal or Insiders; when the other edition already has the solution open, reuse that instance. Unit 4 split; TDD tests added; unit 5 gets concrete pass criteria and setup steps.
Change: User requires .sln and .slnx support in every solution path; .slnx moves from out of scope into the open-solution unit and the live check.
Change: User decisions on the open questions: (1) an explicit per-call edition argument on ide_open_solution and ide_launch_instance overrides the repo and global settings, including reusing an open instance of the other edition; (2) a folder with both .sln and .slnx prefers .slnx; (3) the tray's per-repo write goes through the service pipe; (4) when Normal is chosen but only Preview/Insiders is installed, fall back and warn, without asking first.
Branch: feat/vs-edition-setting
Worktree: F:\source\McpBridge-wt\vs-edition-setting

## Units

### Unit 2: Store the global and repo values
Status: done
Review: model=sonnet prompt=0f3784d367c5
Second Sonnet review. RepoSettingsFile.FindRepoRootFromFolder already walks up to .git (worktrees covered); RepoSettings.FindRepoRoot and IdeSolutionOpener.TryBrokerLaunchAsync duplicate it. Repo file is committed: each tray write changes its hash and the allow-all approval (AllowAllStore.cs:85-101) — accepted by user. TraySettings.Write drops unknown keys today; must read-modify-write. Global ProgramData write must go through the service pipe (user cannot write ProgramData). Service runs as LocalSystem.
Commit: 592120cf

Repo: move preferredIde and eventFilter, and add visualStudioEdition, to <repo root>\.aidevhelpers\settings.json through RepoConfig (keep unknown keys). Reuse RepoSettingsFile.FindRepoRootFromFolder for the repo root; remove the duplicates in RepoSettings.FindRepoRoot and IdeSolutionOpener.TryBrokerLaunchAsync. Existing .claude\aidevhelpers.json values are read as a fallback once, then the new file is written. Global: %ProgramData%\AiDevHelpers\settings.json, read by EditionResolver. The tray writes it through the service pipe (as policy.json is written), not directly, because the user cannot write ProgramData. TraySettings.Write must keep unknown keys (today it writes only startup). Green on unit 1 tests.

### Unit 3: Failing tests for edition resolution
Status: pending

Write the failing tests first and record the red run. EditionResolver in src/Common (add to the existing src/Common/tests). Order: repo value in <repo root>\.aidevhelpers\settings.json (key visualStudioEdition), then the global value in %ProgramData%\AiDevHelpers\settings.json, then Normal. Values: Normal (newest stable install) or Insiders (prerelease install), case-insensitive. Normal maps to null in DevenvLauncher.Select, which is unchanged. Unknown or non-string values fall back to Normal with a warning. Tests: repo over global over default; each value; lowercase; a number; an unknown string; a non-string type; two Insiders installs (highest version wins); chosen edition missing falls back to the other install and reports that it fell back (Find returns a result record with a FellBack flag, not a bare string). Files: src/MCP/Core/tests/Services/DevenvLauncherTests.cs.

### Unit 4: Tray UI control
Status: pending

Global: a Visual Studio edition control in the tray Settings window (Normal or Insiders), written through the service pipe. The service needs a named pipe message and handler for a global edition write; name it in this unit. Per repo: an edition control for a repo chosen from RecentRepos only (not any folder), with a Follow global choice. Show the effective value when Follow global is chosen, and whether the chosen edition is installed. When RecentRepos is empty, show a hint to add a repo instead of an empty picker. Before saving a per-repo edition, warn that the repo's allow-all approval must be re-granted, since the committed settings.json hash changes; the user must confirm. Written to that repo's .aidevhelpers\settings.json. The startup write handler (TrayApp.cs:175) keeps the edition key. Strings in src/Tray/Tray/src/Resources/Strings.resx. Tests: view model logic, and the write path (global through the pipe, per-repo file write), not only the view model. Check the window opens.

### Unit 5: Resolver plumbing and wait-loop edition filter
Status: pending

TDD: add failing tests first, then make them green. Tests: the wait loops in IdeInstanceLifecycle (around :109-112) and IdeSolutionOpener (around :131) do not count an instance of another edition as started; the filter uses the edition Find returned (after fallback), not the raw setting. DevenvLauncher.Open and Find take the resolved edition; ISolutionLauncher.LaunchDevenv and its fakes in IdeSolutionOpenerTests change too. IdeInstanceLifecycle.LaunchAsync uses the resolved edition when the tool gives none. ExecutablePathOf (private at IdeInstanceLifecycle :231) moves to a shared place so both wait loops can use it. Full MCP Core and IdeHelpers test projects green.

### Unit 6: Open-solution edition behavior and .sln/.slnx discovery
Status: pending

TDD: add failing tests first. Solution discovery accepts both .sln and .slnx everywhere a solution file is searched: FindSolutionFile (IDELauncherService around :281, currently *.sln only) and any other place that searches for a solution, found by grep before the change. Tests cover a folder with only .slnx, only .sln, and both (prefers .slnx and reports that the .sln was ignored). IdeSolutionOpener.OpenAsync (around :97-101): without an explicit per-call edition argument, when the other edition already has the solution open, reuse that instance; with an explicit per-call argument, that argument overrides the repo and global settings and the other edition's instance is not reused. Say which edition was used. When no instance of the chosen edition has the solution open, open with the chosen edition. IDELauncherService.LaunchVisualStudio (around :208-211) uses the resolved edition; its reuse check (around :46) also checks the edition. Full MCP Core and IdeHelpers test projects green.

### Unit 7: Brokered launch passes the edition to open-solution.ps1
Status: pending

Blocked until the script contract is confirmed. Answered: the repo's .aidevhelpers\open-solution.ps1 takes a named parameter -Edition with the value Normal or Insiders. TryBrokerLaunchAsync (IdeSolutionOpener around :28-46) passes the resolved edition as -Edition. The script is not in this repo; its change is made in the repo that owns it, and this unit only changes the caller. Tests: the argument is passed with the resolved value. Full MCP Core and IdeHelpers test projects green.

### Unit 8: Live check (needs you)
Status: pending

Setup (before cases): both Visual Studio editions installed on the test machine (confirmed); the repo's allow-all approval re-granted after the settings.json change (a precondition, not a case); run the elevated case in this session, with the UAC prompt approved by the user. Put the steps in a script so the run repeats. Pass criteria per case: (1) none open: ide_open_solution opens the chosen edition and reports it. (2) other edition already has the solution open: reuses that instance and reports which edition. (3) repo override beats the global value: the repo file's visualStudioEdition is used. (4) chosen edition missing: falls back to the other install and reports that it fell back. (5) repo file with an invalid or unknown-type value: falls back to Normal and logs a warning. (6) global value written through the service pipe by a non-admin tray: the service accepts it and the next launch uses it. (7) brokered path with an approved allow-all script: -Edition is passed and the launch uses the resolved edition. (8) a .slnx-only folder and a .sln-only folder each open in the chosen edition. Each case records the result in the run log.
