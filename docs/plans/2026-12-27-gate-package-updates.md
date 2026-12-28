# Gate applies package updates, one commit per package
State: implementing
Change: Unit 1 review found the step had no representation, no lite/full mode, no position or failure rule, no dirty-tree guard, and missed full-gate.md. User decided: apply by default with a per-repo opt-out; replace the advisory line; lite/full as a mode on gate_plan and gate_run.
Change: Second unit 1 review: no step representation, no lite step source, no reference-file substitution rules, no opt-out format, no dirty-tree or protected-branch rules, no solution selection. User decided: dirty tree skips and reports; lite runs the lite-gate.md checks plus the update step; wip, dev and main skip updates; submodule solutions are updated too.
Change: Third unit 1 review: lite steps had no source; repos without a lite block had no rule; DetectStack was not substituted; submodule tests and solution selection were missing; the .NET 10 verb form was missed; malformed rules were undefined. User decided: lite steps come from a new gate block in lite-gate.md; a repo with no lite block runs the detected-stack subset plus the update step; a superproject false turns off submodules too; malformed or non-boolean packageUpdates is treated as default on, with a warning in the report.
Change: Fourth unit 1 review (about 17 findings). User decided: keep lite mode, and gate_run gains step kinds that call the lite-gate.md MCP tools; an opted-out repo's advisory outdated line is removed (no outdated check). Lite and full steps, the no-stack check, submodule build coverage, warnings in replies, command text on one GateStep property and the mode tests are restated below.
Change: Recorded unit 1 review (3f72b055) folded in: both lite paths insert the update step at index 0; lite-gate.md block lists exact commands per stack; no-stack check runs after update steps; warnings returned by Plan and gate_plan/gate_run; root normalised once; submodule dedupe by URL; verify steps per updated solution; marker-file tests for the plain runner and for mode; one command-text property used in three places; solution selector counts defined; --include-transitive form covered; empty or unclosed lite block is an error naming lite-gate.md.
Change: Restore units 2 to 6 dropped by the previous revise, which sent only unit 1. Unit 1 text is unchanged from 09b427e5.
Change: Pass 2 review (a9e2ec28) folded in: submodule-owned projects are excluded from the root update and each file is attributed to its owning repo; GateStep carries WorkingDirectory; verify steps defined per mode with exact lists; lite-gate.md block grammar defined and unknown tools are errors; full mode inserts index 0 always; update step only when a solution is selected; submodule boundary via .gitmodules; root falls back to the given folder and Plan returns it; RepoRules warns on non-object JSON and gains packageUpdates; all dotnet steps assert the selected solution; removal-form theory test; npm detection test with a root package.json. Units 2 to 6 unchanged.
Rechecks: plan=2 implementation=0
Branch: feature/package-update-plan
Worktree: F:\source\McpBridge-wt\format-fix

## Units

### Unit 1: Planner: step kinds, modes, substitution, solutions and opt-out
Status: pending
Review: model=sonnet prompt=ff5191f49e38
[high] No item covers a repo with no lite block. Add the exact lite subset per stack (dotnet, npm, pip, go, cargo). Treat an absent block as the fallback and a present but empty or unclosed block as an error. Assert the exact list for each. [high] Lite steps 2, 4 and 5 build and test each changed project and each project test_affected lists, so the list depends on run-time output. Define an expanding step kind or a planner input of affected projects. Test that two affected projects yield two builds and two test runs. [high] "Unknown tool names are errors" rejects the shell lines lite-gate.md needs (npm lint/test/build, gate-plugins.ps1, dotnet build of a csproj). State that the block accepts Command lines as well as tool lines, how they are told apart, and test a conditional command line. [high] Nothing says who evaluates changed files; Plan has no git access. Inject a changed-files provider (working tree vs HEAD, including untracked). Test condition true, condition false and provider failure (an error, not a silent skip). [high] Tests of WorkingDirectory in the planner would pass even if execution ignored it. GateRunner and GateStepRouter pass one root to every step, including the gate-tpm -Root argument. Require GateRunner to use step.WorkingDirectory, with a fake-runner test that records the directory per step for a root plus submodule plan. [high] The submodule-ownership test has no observable output. Add an explicit owned or excluded project list to the PackageUpdate step and assert it, or move the item and its test to unit 2. [medium] Coverage for "add build and test only where full-gate.md does not cover it" is undefined. This repo uses pwsh -File scripts/gate-build.ps1 and path-qualified external/Plugins solutions. Define coverage as resolved solution path plus verb, with wrappers never counted. Added steps go after the reference steps. Test a path-qualified line and a wrapper line. [medium] Normalising to the nearest root makes a run inside a submodule ignore the superproject's packageUpdates false. Walk up through parents whose .gitmodules lists the path when resolving opt-out. Test a run inside a submodule under an opted-out superproject. [low] Selector tests cover only two .sln files. Add two .slnx, one .slnx plus two .sln (say whether it throws or wins), and the same error through Plan with a reference file. [low] No test plans this repo's committed full-gate.md and lite-gate.md in both modes. Add one that asserts the step list. [low] A lite run where every condition is false and no update applies gives zero steps, and results.All reports ok. Define this outcome as nothing to run and test it. QUESTION: For a repo with no lite gate block, which detected steps make up lite for each stack (npm ci, whole-solution dotnet build)?

- [ ] GateStep gets a Kind (Command, PackageUpdate, or a tool kind for each lite-gate.md MCP check) and a WorkingDirectory. One command-text property feeds GateRunner, gate_plan and the result. Tests assert WorkingDirectory per step.
- [ ] Mode is lite or full, case-insensitive; empty or omitted is full; unknown returns ok false and runs nothing. Tests use different lite and full blocks, each writing its own marker, asserting exact step lists and markers.
- [ ] lite-gate.md gets a machine-read gate block with a defined line grammar: tool name, arguments, and an optional condition on changed files. Unknown tool names are errors. Tests for the grammar and each tool kind. An empty or unclosed block is an error naming lite-gate.md.
- [ ] Lite and full verify steps: a selected solution gets its update step at index 0 in both modes. Lite never builds the whole root solution (lite-gate.md forbids it); lite runs only affected-project checks. Full adds build and test for each updated solution only where full-gate.md does not already cover it; duplicates are skipped and opted-out solutions are skipped. Assert the exact list in each mode.
- [ ] Update step inserted at index 0 in full mode whether or not an outdated line was removed; several update steps keep root-then-submodule order. Only when a solution is selected: npm-only, pip-only, go and cargo repos get no PackageUpdate step in either mode (test both).
- [ ] Substitution removes every dotnet list package --outdated and dotnet package list --outdated line (with or without !, matched on tokens, including --include-transitive and a solution between list and package), as a theory over every removal form. Keep cases: --vulnerable, --deprecated, plain dotnet list package, pip --outdated. An opted-out repo loses the outdated line with no replacement. Assert the whole ordered list.
- [ ] Solution selector, root only, for both paths: more than one .slnx, or more than one .sln, throws InvalidOperationException; one .slnx wins over one .sln; .slnf and .slnLaunch ignored; subfolders not picked. Every dotnet step in the SolutionSelectorPrefersSlnxOverSln test is asserted to name App.slnx.
- [ ] Submodule-owned projects are excluded from the root update; each file is attributed to its owning repo, which applies its own opt-out. Test a root solution that references a submodule project.
- [ ] Submodules come from .gitmodules, nested ones deduped by URL (root checkout wins). A folder counts as a submodule only if its parent's .gitmodules lists its path. Tests: root then submodules in order; uninitialised or empty submodule; no solution in a submodule; root with no solution but a submodule with one; none anywhere gives no step; a linked worktree nested in a repo with false is not a submodule.
- [ ] Root is normalised once: the repo root when one is found, else the given folder. Plan returns the normalised root and GateTools passes it to GateRunner. Tests with temp roots that have no .git.
- [ ] Opt-out: packageUpdates in .aidevhelpers/repo-rules.json at the root. A superproject false turns off its submodules; a submodule may set true. RepoRulesFile.Read warns on valid JSON that is not an object (test []); packageUpdates is written in Write, included in IsEmpty, with a round-trip test. Non-boolean values and malformed files: default on with a warning. Plan returns steps and warnings; gate_plan and gate_run return warnings. Tests for each case and a subfolder run.
- [ ] Plain command runner fails a non-Command kind without launching; marker-file test asserts nonzero exit and no marker.
- [ ] Required commands: outdated entries dropped from missingRequiredCommands; computed for full mode only. Tests.
- [ ] DetectsDotnetAndNpmStacks puts a root package.json in place and asserts the whole list.
- [ ] Edit full-gate.md, lite-gate.md (new block; lines 5-6, 12-36, 40), full-gate.md lines 46-47, gate_plan and gate_run Description attributes, GatePlanner doc comments, mcp-tools.md lines 121-122, GateHelper SKILL.md.
- [ ] Update tools.snapshot.json, hardcoded-strings-allowlist.txt, GatePlannerTests expected names (DetectsDotnetAndNpmStacks, ReferenceFileWinsOverDetection), GateHelper SelfTest.md.
- [ ] Tests green. Unit stays unmerged until unit 4 is green.

### Unit 2: Router, tool-kind steps, updater, dirty-tree and protected-branch skips
Status: pending

- [ ] Router sends PackageUpdate to an injected updater and tool kinds to an injected tool runner; neither reaches the command runner. Test it.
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
