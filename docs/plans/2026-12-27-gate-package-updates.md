# Gate applies package updates, one commit per package
State: implementing
Change: Unit 1 review found the step had no representation, no lite/full mode, no position or failure rule, no dirty-tree guard, and missed full-gate.md. User decided: apply by default with a per-repo opt-out; replace the advisory line; lite/full as a mode on gate_plan and gate_run.
Change: Second unit 1 review: no step representation, no lite step source, no reference-file substitution rules, no opt-out format, no dirty-tree or protected-branch rules, no solution selection. User decided: dirty tree skips and reports; lite runs the lite-gate.md checks plus the update step; wip, dev and main skip updates; submodule solutions are updated too.
Change: Third unit 1 review: lite steps had no source; repos without a lite block had no rule; DetectStack was not substituted; submodule tests and solution selection were missing; the .NET 10 verb form was missed; malformed rules were undefined. User decided: lite steps come from a new gate block in lite-gate.md; a repo with no lite block runs the detected-stack subset plus the update step; a superproject false turns off submodules too; malformed or non-boolean packageUpdates is treated as default on, with a warning in the report.
Change: Fourth unit 1 review (about 17 findings). User decided: keep lite mode, and gate_run gains step kinds that call the lite-gate.md MCP tools; an opted-out repo's advisory outdated line is removed (no outdated check). Lite and full steps, the no-stack check, submodule build coverage, warnings in replies, command text on one GateStep property and the mode tests are restated below.
Branch: feature/package-update-plan
Worktree: F:\source\McpBridge-wt\format-fix

## Units

### Unit 1: Planner: step kinds, modes, substitution, solutions and opt-out
Status: pending
Review: model=sonnet prompt=1366a895a914
[high] Lite gets the update step only when there is no lite block; a repo with a lite block never gets it. Both lite paths must insert it at index 0. [high] lite-gate.md checks are MCP tool calls, not gate-block commands. List the exact commands in the new block, or add step kinds for the tools. [high] "Detected-stack subset" is undefined. List lite steps per stack (dotnet, npm, pip, go, cargo) and assert each exactly. [medium] Plan throws NoKnownStack when the root has no solution. Run the no-stack check after update steps are added. [medium] The opt-out must define whether the outdated line is removed. Test full-gate.md and DetectStack with packageUpdates false. [medium] The bad-rules warning has nowhere to go. Return steps plus warnings from Plan, and add warnings to gate_plan and gate_run replies. [medium] "Found from the passed folder" conflicts with reading full-gate.md from root. Normalise to the repo root once. [medium] FindRepoRootFromFolder stops at a submodule's .git file. Decide whether the walk goes up to the superproject, and test it. [medium] A bad submodule value versus a superproject false is undefined. Define inheritance and test it. [medium] Nested .gitmodules duplicates a repo (external/IdeHelpers contains ProcessHelpers). Dedupe by URL, root checkout wins. [medium] Update steps for submodule solutions have no build or test steps to verify them. Add verify steps per updated solution. [medium] gate_plan passes command texts to MissingGateCommands. Drop outdated entries from the required list and compute it for full mode only. [medium] The plain-runner test would pass if cmd /c merely failed. Use a marker-file test and assert no marker. [medium] Mode tests would pass if mode were ignored. Use different lite and full blocks, each writing its own marker. [low] Command text is rebuilt in three places. Use one GateStep property for all three. [low] Solution selector is ambiguous for mixed .slnx and .sln counts. Define it and test the cases. [low] Add the solution-between-list-and-package form with --include-transitive as a removed case. [low] An empty or unclosed lite block is undefined. Make it an error naming lite-gate.md, and test it.

- [ ] GateStep gets a Kind: Command, PackageUpdate, or a tool kind for each lite-gate.md MCP check (test_affected, lint_check, resx_check, project_audit, run_tests). Command text lives on one GateStep property used by GateRunner, gate_plan and the result. A PackageUpdate step has a solution, a name, a tool, a command text and AllowFailure false. Never built from gate-line text.
- [ ] Mode is lite or full, case-insensitive; empty or omitted is full; unknown returns ok false and runs nothing. Lite and full blocks differ; tests assert the exact ordered step list for each, and that unknown never runs.
- [ ] Lite steps come from a new gate block in lite-gate.md. Both lite paths (block present or detected-stack subset) insert the update step at index 0. An empty or unclosed lite block is an error naming lite-gate.md. A repo with no lite block runs the detected-stack subset, listed per stack (dotnet, npm, pip, go, cargo) and asserted exactly.
- [ ] Full steps come from full-gate.md, or DetectStack when there is no file. Substitution applies to both.
- [ ] Substitution removes every dotnet list package --outdated and dotnet package list --outdated line (with or without !, matched on tokens, including --include-transitive and the solution between list and package). Keep cases: --vulnerable, --deprecated, plain dotnet list package, pip --outdated. An opted-out repo loses the outdated line and gets no replacement. Tests assert the whole ordered list.
- [ ] One solution selector for both paths: only .slnx or .sln at a folder root. Two .slnx, two .sln, or .slnx plus two .sln throw InvalidOperationException. .slnf and .slnLaunch are ignored; subfolder solutions are not picked. The no-stack check runs after the update steps are added.
- [ ] Submodules come from .gitmodules, nested ones deduped by URL (the root checkout wins). Tests: root then submodules in order; uninitialised or empty submodule; submodule with no solution; root with no solution but a submodule with one; no solution anywhere gives no step.
- [ ] Opt-out: packageUpdates in .aidevhelpers/repo-rules.json, read from the repo root (a submodule's own .git file does not stop the walk; the walk goes to the superproject). Superproject false turns off its submodules; a submodule may set true. A malformed file or non-boolean value is treated as default on and adds a warning. Plan returns steps and warnings; gate_plan and gate_run return warnings too. Tests cover each case, a subfolder run, and a bad submodule value that inherits the parent.
- [ ] Plain command runner fails a non-Command kind without launching: a marker-file test asserts a nonzero exit and no marker.
- [ ] Edit full-gate.md, lite-gate.md (new block; lines 5-6, 30-35 and 40 reworded), the prose at full-gate.md lines 46-47, the Description attributes of gate_plan and gate_run, GatePlanner doc comments, mcp-tools.md lines 121-122 and GateHelper SKILL.md.
- [ ] Update tools.snapshot.json, hardcoded-strings-allowlist.txt, GatePlannerTests expected names, DetectsDotnetAndNpmStacks and GateHelper SelfTest.md. Drop outdated entries from missingRequiredCommands; compute it for full mode only.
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
