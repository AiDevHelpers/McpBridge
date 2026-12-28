# Gate applies package updates, one commit per package
State: implementing
Branch: feature/package-update-plan
Worktree: F:\source\McpBridge-wt\format-fix

## Units

### Unit 1: Gate plans the update step instead of an advisory list
Status: pending

- [ ] Failing test: lite and full gate plans include a package update step, not the advisory dotnet list --outdated line.
- [ ] GatePlanner emits the update step in both gates; the advisory line is removed.
- [ ] Lint and gate-plan tests green.

### Unit 2: Update runner follows the .NET version rule
Status: pending

- [ ] Failing test: net10.0 project gets no 11.x package; net48 gets a version its framework supports; a new major of a non-framework package is applied.
- [ ] Gate calls package_restore, then package_update_plan with the repo's preferred IDE (default VisualStudio), then package_update_confirm.
- [ ] Skipped packages and their reasons are written to the gate report.
- [ ] Tests green.

### Unit 3: One commit per updated package
Status: pending

- [ ] Failing test: each applied package yields one commit touching only the project files that changed for it.
- [ ] Gate commits per package after its update applies, with a message naming the package, old and new version.
- [ ] Tests green.

### Unit 4: Gate reverts a package whose checks fail
Status: pending

- [ ] Failing test: when build or test fails after a package commit, that commit is reverted and the gate reports the package.
- [ ] Gate runs format, build and test after the updates and reverts failing package commits one at a time.
- [ ] Tests green.

### Unit 5: Docs and tool snapshot
Status: pending

- [ ] Update full-gate.md, lite-gate.md, features.md and ide-bridge.md to describe the update step.
- [ ] Regenerate tools.snapshot.json only if a tool schema changed.
- [ ] DocsMatchCodeTests green.

### Unit 6: Live check through the bridge
Status: pending

- [ ] Run the gate on this repo through the bridge.
- [ ] Confirm one commit per package and no net10.0 project moved to an 11.x package.
- [ ] Record the result in the plan.
