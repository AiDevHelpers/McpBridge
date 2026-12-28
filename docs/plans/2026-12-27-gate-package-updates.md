# Gate applies package updates, one commit per package
State: implementing
Change: Unit 1 review found the step had no representation, no lite/full mode, no position or failure rule, no dirty-tree guard, and missed full-gate.md. User decided: apply by default with a per-repo opt-out; replace the advisory line; lite/full as a mode on gate_plan and gate_run.
Change: Second unit 1 review: no step representation, no lite step source, no reference-file substitution rules, no opt-out format, no dirty-tree or protected-branch rules, no solution selection. User decided: dirty tree skips and reports; lite runs the lite-gate.md checks plus the update step; wip, dev and main skip updates; submodule solutions are updated too.
Change: Third unit 1 review: lite steps had no source; repos without a lite block had no rule; DetectStack was not substituted; submodule tests and solution selection were missing; the .NET 10 verb form was missed; malformed rules were undefined. User decided: lite steps come from a new gate block in lite-gate.md; a repo with no lite block runs the detected-stack subset plus the update step; a superproject false turns off submodules too; malformed or non-boolean packageUpdates is treated as default on, with a warning in the report.
Branch: feature/package-update-plan
Worktree: F:\source\McpBridge-wt\format-fix

## Units

### Unit 1: Planner: step kind, modes, substitution, solutions and opt-out
Status: pending

- [ ] GateStep gets a Kind (Command or PackageUpdate). A PackageUpdate step has a solution path, a name, a tool and a command text for gate_plan output, and AllowFailure false. It is never built from gate-line text.
- [ ] Mode is lite or full, case-insensitive; empty or omitted means full. Unknown returns ok false and runs nothing. Test gate_plan and gate_run for omitted, empty, lite, Lite, full and unknown.
- [ ] Lite steps come from a new gate block in lite-gate.md (machine-read, like full-gate.md). A repo with no lite block runs the detected-stack subset plus the update step. Test both.
- [ ] Full steps come from full-gate.md, or from DetectStack when there is no file. Substitution applies to both paths.
- [ ] Substitution removes every dotnet list package --outdated and dotnet package list --outdated line (with or without !, matched on tokens), and inserts one PackageUpdate step per solution at index 0. Keep-this-line cases: --vulnerable, --deprecated, plain dotnet list package, pip --outdated. Assert the whole ordered step list.
- [ ] One solution selector for both paths: only .slnx or .sln at a folder root; .slnx wins; several in one folder is an error; .slnf and .slnLaunch are ignored; subfolder solutions are not picked. Tests with .slnx, .sln and .slnf together.
- [ ] Submodules come from .gitmodules, nested ones included. Tests: root then submodules in .gitmodules order; uninitialised or empty submodule; submodule with no solution; root with no solution but a submodule with one; no solution anywhere gives no step.
- [ ] Opt-out: packageUpdates in .aidevhelpers/repo-rules.json at the repo root, found from the passed folder. A false at the superproject also turns off its submodules; a submodule may set true for itself. A malformed file, a non-object file or a non-boolean value is treated as default on, with a warning in the gate report. Tests for each case and for a run from a subfolder, asserting the whole step list.
- [ ] Plain command runner fails a non-Command kind without launching anything. Test it.
- [ ] Edit full-gate.md, lite-gate.md (new block; lines 5-6 and 40 reworded), the prose at full-gate.md lines 46-47, and the Description attributes of gate_plan and gate_run. Update GatePlanner doc comments, mcp-tools.md lines 121-122 and GateHelper SKILL.md.
- [ ] Update tools.snapshot.json, hardcoded-strings-allowlist.txt, GatePlannerTests expected names, DetectsDotnetAndNpmStacks and GateHelper SelfTest.md.
- [ ] Tests green. Unit stays unmerged until unit 4 is green.

### Unit 2: Router, updater, dirty-tree and protected-branch skips
Status: pending

- [ ] Router sends PackageUpdate to an injected updater and never to the command runner. Test it.
- [ ] A dirty working tree skips the update step and reports it. Other steps still run. Test it.
- [ ] On wip, dev and main the update step is skipped and reported. Test it.
- [ ] A missing updater fails the step without editing any file. Test it.
- [ ] Updater: package_restore, then package_update_plan (repo's preferred IDE, default VisualStudio), then package_update_confirm. Skipped packages and reasons go to the gate report. A new major of a non-framework package is applied; the .NET version rule still caps framework packages.
- [ ] Tests green. Unit stays unmerged until unit 4 is green.

### Unit 3: One commit per updated package, per repo
Status: pending

- [ ] Failing test: each applied package yields one commit touching only the project files changed for it.
- [ ] The gate commits in the repo that owns the solution (superproject or submodule). Message names the package and old and new versions.
- [ ] Superproject pin moves for submodule commits are not made by the gate; the report lists them for you.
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
