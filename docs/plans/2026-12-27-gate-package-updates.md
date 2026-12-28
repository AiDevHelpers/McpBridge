# Gate applies package updates, one commit per package
State: implementing
Change: Unit 1 review found the step had no representation, no lite/full mode, no position or failure rule, no dirty-tree guard, and missed full-gate.md. User decided: apply by default with a per-repo opt-out; replace the advisory line; lite/full as a mode on gate_plan and gate_run.
Change: Second unit 1 review: no step representation, no lite step source, no reference-file substitution rules, no opt-out format, no dirty-tree or protected-branch rules, no solution selection. User decided: dirty tree skips and reports; lite runs the lite-gate.md checks plus the update step; wip, dev and main skip updates; submodule solutions are updated too.
Change: Third unit 1 review: lite steps had no source; repos without a lite block had no rule; DetectStack was not substituted; submodule tests and solution selection were missing; the .NET 10 verb form was missed; malformed rules were undefined. User decided: lite steps come from a new gate block in lite-gate.md; a repo with no lite block runs the detected-stack subset plus the update step; a superproject false turns off submodules too; malformed or non-boolean packageUpdates is treated as default on, with a warning in the report.
Change: Fourth unit 1 review (about 17 findings). User decided: keep lite mode, and gate_run gains step kinds that call the lite-gate.md MCP tools; an opted-out repo's advisory outdated line is removed (no outdated check). Lite and full steps, the no-stack check, submodule build coverage, warnings in replies, command text on one GateStep property and the mode tests are restated below.
Change: Recorded unit 1 review (3f72b055) folded in: both lite paths insert the update step at index 0; lite-gate.md block lists exact commands per stack; no-stack check runs after update steps; warnings returned by Plan and gate_plan/gate_run; root normalised once; submodule dedupe by URL; verify steps per updated solution; marker-file tests for the plain runner and for mode; one command-text property used in three places; solution selector counts defined; --include-transitive form covered; empty or unclosed lite block is an error naming lite-gate.md.
Change: Restore units 2 to 6 dropped by the previous revise, which sent only unit 1. Unit 1 text is unchanged from 09b427e5.
Change: Pass 2 review (a9e2ec28) folded in: submodule-owned projects are excluded from the root update and each file is attributed to its owning repo; GateStep carries WorkingDirectory; verify steps defined per mode with exact lists; lite-gate.md block grammar defined and unknown tools are errors; full mode inserts index 0 always; update step only when a solution is selected; submodule boundary via .gitmodules; root falls back to the given folder and Plan returns it; RepoRules warns on non-object JSON and gains packageUpdates; all dotnet steps assert the selected solution; removal-form theory test; npm detection test with a root package.json. Units 2 to 6 unchanged.
Change: Pass 3 review (76c1a1de) folded in with the user's choice to keep lite. Lite gets an expanding step kind (foreach changed project: build and test each changed or affected project, the count known only at run time) and a changed-files provider injected into Plan (working tree vs HEAD, including untracked; provider failure is an error). The block accepts Command lines and tool lines (prefix tool:) and a changed-file condition (if changed glob). A repo without a lite block gets the update step plus the foreach build and test over changed projects. WorkingDirectory is used by GateRunner, tested per step. Submodule-owned projects are listed on the PackageUpdate step. Coverage is resolved solution path plus verb, wrappers never counted; added steps go after the reference steps. Opt-out is resolved through parents whose .gitmodules lists the path. An all-false lite run is nothing to run. Units 2 to 6 unchanged.
Rechecks: plan=3 implementation=0
Branch: feature/package-update-plan
Worktree: F:\source\McpBridge-wt\format-fix

## Units

### Unit 1: Planner: step kinds, modes, substitution, solutions and opt-out
Status: pending
Review: model=sonnet prompt=f07f7d628706
[high] Wrappers never counting breaks this repo's full gate: full-gate.md builds AiDevHelpers.slnx only through pwsh -File scripts/gate-build.ps1, so an appended dotnet build AiDevHelpers.slnx always fails on the VSIX project. Let a reference line declare the solution it covers (a covers annotation), or add verify steps only for solutions no line covers. Assert this repo's planned full list has no dotnet build AiDevHelpers.slnx. [high] ForEachChanged expands at run time in unit 2, yet unit 1 asserts two builds and two test runs. Define the expansion seam in unit 1: a pure function with injected changed-files and affected-tests providers. Affected projects need a dependency lookup (test_affected) that the changed-files provider cannot supply. Test a changed source project that yields a different affected test project. [high] The changed-file to project mapping is undefined: nearest project file, deleted or renamed files, Directory.Build.props and Directory.Packages.props, files owned by no project, non-test projects (build only, no test run). State the rules and add one test per case. [high] ForEachChanged's dotnet build of a csproj fails on src/Installers/Vs2026/Installer, which needs Framework MSBuild (MSB4018). Let a foreach line carry a per-path command override, and test that a change in that folder plans MSBuild. [high] The tool-line grammar has no argument syntax or placeholders (root, changed file, changed project), but lite-gate.md needs string_scan per changed file, localization_sync_check per project folder and run_tests with solutionPath and project. The if-changed glob cannot express Strings.Get/Format additions or .cs outside a tests folder. Define placeholders, per-file and per-project repetition, and include/exclude globs, or name the lite conditions deliberately widened. Test substitution on exact arguments. [medium] Tool steps have no pass/fail rule. lite-gate.md fails on lint error, resx missing, localization placeholder-mismatch and audit error, while unused and untranslated only report. Define the fail condition per known tool and test each. [medium] The foreach test step does not say whether it uses dotnet test or run_tests, or its filter. An unfiltered per-project run includes Category=Tpm tests, which the full gate excludes. Specify the command and filter and assert them exactly. [medium] The changed-files provider does not look inside submodules, so an edit in external/* maps to no project and lite reports nothing to run. Recurse into submodules and test a change that exists only inside one. [medium] Uncommitted GatePlannerTests.cs changes conflict with the plan: ReferenceOutdatedLineInAnyVerbOrder expects only PackageUpdate, and ReferenceVulnerableAndPlainList expects exactly 4 steps. State when verify steps are added (only for solutions selected for update, none when opted out), update both expectations, and name the test file in the unit. [medium] .gitignore line 102 (.aidevhelpers/*) ignores repo-rules.json, so the opt-out cannot be committed here. Add !.aidevhelpers/repo-rules.json in this unit, and have Plan warn when the file holding packageUpdates is ignored. [medium] The solution selector does not say what happens in a submodule with two solutions. Apply the same selector to each submodule and test the two-solution case. [low] A non-boolean packageUpdates reads as unset, and RepoRulesFile.Write removes the key on repo setup, silently deleting what was typed. Write the key only when the value is non-null, and test that a rewrite keeps a bad value. [low] No test checks that full mode never calls the changed-files provider. Add a full-mode test with a throwing provider.

- [ ] GateStep gets a Kind: Command, PackageUpdate, Tool (prefix tool: in the block), or ForEachChanged (expands at run time, one build and one test per changed or affected project). Every step has a WorkingDirectory. One command-text property feeds GateRunner, gate_plan and the result.
- [ ] Plan takes an injected changed-files provider (working tree vs HEAD, including untracked). Tests: condition true, condition false, provider failure is an error, never a silent skip.
- [ ] Mode is lite or full, case-insensitive; empty or omitted is full; unknown returns ok false and runs nothing. Tests use different lite and full blocks, each writing its own marker, asserting exact step lists and markers.
- [ ] lite-gate.md gets a machine-read gate block. Lines are Command lines (run as written), tool: lines (MCP tool name and arguments), foreach lines (ForEachChanged), and an optional if changed glob condition. Unknown tool names are errors. Tests for each line form. An empty or unclosed block is an error naming lite-gate.md.
- [ ] Lite without a lite block: the update step (when a solution is selected) plus ForEachChanged build and test over changed projects. Lite never builds the whole root solution. Assert the exact list per stack (dotnet, npm, pip, go, cargo), and that two changed projects yield two builds and two test runs.
- [ ] Full steps come from full-gate.md or DetectStack. Coverage rule: a solution counts as covered when its resolved path and verb match an existing step; wrappers (pwsh -File scripts/...) never count. Added build and test steps go after the reference steps. Tests: a path-qualified line and a wrapper line.
- [ ] Update step at index 0 in full mode whether or not an outdated line was removed; several update steps keep root-then-submodule order. Only when a solution is selected: npm-only, pip-only, go and cargo repos get no PackageUpdate step in either mode.
- [ ] Substitution removes every dotnet list package --outdated and dotnet package list --outdated line (with or without !, matched on tokens, including --include-transitive and a solution between list and package), as a theory over every removal form. Keep cases: --vulnerable, --deprecated, plain dotnet list package, pip --outdated. An opted-out repo loses the outdated line with no replacement. Assert the whole ordered list.
- [ ] Solution selector, root only: more than one .slnx, or more than one .sln, throws InvalidOperationException; one .slnx wins over one .sln; .slnf and .slnLaunch ignored; subfolders not picked. Tests cover two .slnx, two .sln, one .slnx plus two .sln, and the same error through Plan with a reference file. Every dotnet step names App.slnx.
- [ ] Submodule-owned projects are excluded from the root update. The PackageUpdate step lists its owned projects and its excluded projects; the test asserts both lists.
- [ ] Submodules come from .gitmodules, nested ones deduped by URL (root checkout wins). A folder counts as a submodule only if its parent's .gitmodules lists its path. Tests: root then submodules in order; uninitialised or empty submodule; no solution in a submodule; root with no solution but a submodule with one; none anywhere gives no step; a linked worktree nested in a repo with false is not a submodule.
- [ ] Root is normalised once: the repo root when found, else the given folder. Plan returns it and GateTools passes it to GateRunner. Tests with temp roots that have no .git.
- [ ] Opt-out: packageUpdates in .aidevhelpers/repo-rules.json at the root. Resolved through parents whose .gitmodules lists the path, so a run inside a submodule under an opted-out superproject is opted out. A superproject false turns off its submodules; a submodule may set true. RepoRulesFile.Read warns on valid JSON that is not an object (test []); packageUpdates is written in Write, included in IsEmpty, with a round-trip test. Non-boolean values and malformed files: default on with a warning. Plan returns steps and warnings; gate_plan and gate_run return warnings.
- [ ] GateRunner uses step.WorkingDirectory. A fake-runner test records the directory per step for a root plus submodule plan, and the gate-tpm -Root argument is checked.
- [ ] Plain command runner fails a non-Command kind without launching; marker-file test asserts nonzero exit and no marker.
- [ ] A lite run where every condition is false and no update applies is nothing to run: results report ok with an explicit nothing-to-run note. Test it.
- [ ] Required commands: outdated entries dropped from missingRequiredCommands; computed for full mode only. Tests.
- [ ] Tests read this repo's committed full-gate.md and lite-gate.md and assert the planned list in both modes.
- [ ] DetectsDotnetAndNpmStacks puts a root package.json in place and asserts the whole list.
- [ ] Edit full-gate.md, lite-gate.md (new block; lines 5-6, 12-36, 40), full-gate.md lines 46-47, gate_plan and gate_run Description attributes, GatePlanner doc comments, mcp-tools.md lines 121-122, GateHelper SKILL.md.
- [ ] Update tools.snapshot.json, hardcoded-strings-allowlist.txt, GatePlannerTests expected names (DetectsDotnetAndNpmStacks, ReferenceFileWinsOverDetection), GateHelper SelfTest.md.
- [ ] Tests green. Unit stays unmerged until unit 4 is green.

### Unit 2: Router, tool-kind steps, updater, dirty-tree and protected-branch skips
Status: pending

- [ ] Router sends PackageUpdate to an injected updater and Tool and ForEachChanged steps to an injected tool runner; neither reaches the command runner. Test it.
- [ ] A dirty working tree skips the update step and reports it; other steps still run. Test it.
- [ ] On wip, dev and main the update step is skipped and reported. Test it.
- [ ] A missing updater fails its step without editing any file. Test it.
- [ ] Updater: package_restore, then package_update_plan (repo's preferred IDE, default VisualStudio), then package_update_confirm. Skipped packages and reasons go to the gate report. A new major of a non-framework package is applied; the .NET rule still caps framework packages.
- [ ] Tests green. Unit stays unmerged until unit 4 is green.

### Unit 3: One commit per updated package, per repo
Status: pending

- [ ] Failing test: each applied package yields one commit touching only the project files changed for it.
- [ ] The gate commits in the repo that owns the solution (superproject or submodule). Message names the package and old and new versions.
- [ ] Superproject pin moves for submodule commits are not made by the gate; the report lists them.
- [ ] Each updated solution gets build and test steps in its own repo, so its updates can be verified.
- [ ] Tests green. Unit stays unmerged until unit 4 is green.

### Unit 4: Gate reverts a package whose checks fail
Status: pending

- [ ] Failing test: when build or test fails after a package commit, that commit is reverted and the gate reports the package.
- [ ] After updates the gate runs format, build and test and reverts failing package commits one at a time.
- [ ] A failure with no package commits is reported as pre-existing, not blamed on packages. Test it.
- [ ] Tests green. Merge units 1 to 4 to wip only now, with the set green.

### Unit 5: Docs and tool snapshot
Status: pending

- [ ] Update features.md and ide-bridge.md for mode, kind, opt-out and skip rules.
- [ ] Regenerate tools.snapshot.json only if a tool schema changed after unit 1; DocsMatchCodeTests green.

### Unit 6: Live check through the bridge
Status: pending

- [ ] Run the gate on this repo through the bridge.
- [ ] Confirm one commit per package and no net10.0 project moved to an 11.x package.
- [ ] Record the result in the plan.
