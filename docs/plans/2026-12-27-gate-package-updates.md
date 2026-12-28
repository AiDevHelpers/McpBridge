# Gate applies package updates, one commit per package
State: implementing
Change: Unit 1 review found the step had no representation, no lite/full mode, no position or failure rule, no dirty-tree guard, and missed full-gate.md. User decided: apply by default with a per-repo opt-out; replace the advisory line; lite/full as a mode on gate_plan and gate_run.
Change: Second unit 1 review: no step representation, no lite step source, no reference-file substitution rules, no opt-out format, no dirty-tree or protected-branch rules, no solution selection. User decided: dirty tree skips and reports; lite runs the lite-gate.md checks plus the update step; wip, dev and main skip updates; submodule solutions are updated too.
Branch: feature/package-update-plan
Worktree: F:\source\McpBridge-wt\format-fix

## Units

### Unit 1: Planner: step kind, mode, substitution and opt-out
Status: pending

- [ ] GateStep gets a Kind (Command or PackageUpdate). A PackageUpdate step carries one solution path and is never built from gate-line text.
- [ ] gate_plan and gate_run take mode lite or full. Omitted is full. Unknown returns ok false and runs nothing. Test both tools for omitted, lite, full and unknown.
- [ ] Lite returns the lite-gate.md checks (changed and affected projects) plus the update step. Full returns the full-gate.md steps plus the update step. Test the exact ordered step list of each.
- [ ] Plan substitution on a reference file: remove every dotnet package --outdated line (with or without !, any args except --vulnerable and --deprecated) and insert one PackageUpdate step per solution at index 0. Root solution first, then submodule solutions. Tests: old line present, absent, several lines, without !, a synthetic fixture with the old line asserting the whole step list.
- [ ] Solution selection: only .slnx or .sln at a folder root. If both exist, .slnx wins. Several solutions in one folder fail with a clear error. Subfolder solutions are not picked. Tests for each.
- [ ] Opt-out: packageUpdates false in .aidevhelpers/repo-rules.json at the repo root. Opted-out repos keep the advisory line as written. Tests: present, absent, false, run from a subfolder. A malformed file fails the step, never reads as no rules.
- [ ] Plain command runner fails a non-Command kind without launching anything. Test it.
- [ ] Edit full-gate.md (this repo's file) and lite-gate.md line 40 and the prose at full-gate.md lines 46-47. Update gate_plan, gate_run and GatePlanner doc comments.
- [ ] Update tools.snapshot.json, hardcoded-strings-allowlist.txt, GatePlannerTests expected names and GateHelper SelfTest.md.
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
