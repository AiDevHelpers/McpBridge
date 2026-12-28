# Gate applies package updates, one commit per package
State: implementing
Change: Unit 1 review found the step had no representation, no lite/full mode, no position or failure rule, no dirty-tree guard, and missed full-gate.md. User decided: apply by default with a per-repo opt-out; replace the advisory line; lite/full as a mode on gate_plan and gate_run.
Branch: feature/package-update-plan
Worktree: F:\source\McpBridge-wt\format-fix

## Units

### Unit 1: Gate modes and the update step in the planner
Status: pending

- [ ] Failing tests: gate_plan takes mode lite or full; an unknown mode is an error; lite and full plans differ and both contain the update step.
- [ ] Failing tests: the update step is the first step (before clean, build, format, test), has restore included, AllowFailure false, and is a reserved kind (not a shell command).
- [ ] Failing tests: a repo with a .slnx or .sln gets exactly one update step; npm-only, pip-only, go and cargo folders get none; npm and pip outdated steps are unchanged in a mixed repo.
- [ ] Failing test: no dotnet step has both list and --outdated, in DetectStack and in Plan() on the repo's real full-gate.md.
- [ ] Failing test: a repo opt-out override removes the update step.
- [ ] Planner: replace the '! dotnet list ... package --outdated' line with the update step in full-gate.md and lite-gate.md; reword the prose at full-gate.md lines 46-47.
- [ ] Lint and gate-plan tests green. Unit stays unmerged until unit 4 is green.

### Unit 2: Update step routed to the package updater
Status: pending

- [ ] Failing test: GateStepRouter sends the reserved update kind to an injected updater and never to the plain command runner.
- [ ] Failing test: the update step refuses a dirty working tree before any edit.
- [ ] Failing test: a failing update step stops the gate.
- [ ] Failing test: an unimplemented or unset updater fails the step without editing any file.
- [ ] Updater: package_restore, then package_update_plan (repo's preferred IDE, default VisualStudio), then package_update_confirm; skipped packages and reasons go to the gate report.
- [ ] Tests green. Unit stays unmerged until unit 4 is green.

### Unit 3: One commit per updated package
Status: pending

- [ ] Failing test: each applied package yields one commit touching only the project files changed for it.
- [ ] Gate commits per package after its update applies, message names the package and old and new versions.
- [ ] Tests green. Unit stays unmerged until unit 4 is green.

### Unit 4: Gate reverts a package whose checks fail
Status: pending

- [ ] Failing test: when build or test fails after a package commit, that commit is reverted and the gate reports the package.
- [ ] Gate runs format, build and test after the updates and reverts failing package commits one at a time.
- [ ] Tests green. Merge units 1 to 4 to wip only now, with the set green.

### Unit 5: Docs, allowlist, SelfTest and tool snapshot
Status: pending

- [ ] Update hardcoded-strings-allowlist.txt (GateHelper|dotnet outdated), GatePlannerTests expected names, and GateHelper SelfTest.md.
- [ ] Update features.md and ide-bridge.md for the mode and update step.
- [ ] Regenerate tools.snapshot.json only if a tool schema changed; DocsMatchCodeTests green.

### Unit 6: Live check through the bridge
Status: pending

- [ ] Run the gate on this repo through the bridge.
- [ ] Confirm one commit per package and no net10.0 project moved to an 11.x package.
- [ ] Record the result in the plan.
