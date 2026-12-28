# Gate applies package updates, one commit per package
State: implementing
Change: Unit 1 review found the step had no representation, no lite/full mode, no position or failure rule, no dirty-tree guard, and missed full-gate.md. User decided: apply by default with a per-repo opt-out; replace the advisory line; lite/full as a mode on gate_plan and gate_run.
Change: Second unit 1 review: no step representation, no lite step source, no reference-file substitution rules, no opt-out format, no dirty-tree or protected-branch rules, no solution selection. User decided: dirty tree skips and reports; lite runs the lite-gate.md checks plus the update step; wip, dev and main skip updates; submodule solutions are updated too.
Change: Third unit 1 review: lite steps had no source; repos without a lite block had no rule; DetectStack was not substituted; submodule tests and solution selection were missing; the .NET 10 verb form was missed; malformed rules were undefined. User decided: lite steps come from a new gate block in lite-gate.md; a repo with no lite block runs the detected-stack subset plus the update step; a superproject false turns off submodules too; malformed or non-boolean packageUpdates is treated as default on, with a warning in the report.
Change: Fourth unit 1 review (about 17 findings). User decided: keep lite mode, and gate_run gains step kinds that call the lite-gate.md MCP tools; an opted-out repo's advisory outdated line is removed (no outdated check). Lite and full steps, the no-stack check, submodule build coverage, warnings in replies, command text on one GateStep property and the mode tests are restated below.
Change: Recorded unit 1 review (3f72b055) folded in: both lite paths insert the update step at index 0; lite-gate.md block lists exact commands per stack; no-stack check runs after update steps; warnings returned by Plan and gate_plan/gate_run; root normalised once; submodule dedupe by URL; verify steps per updated solution; marker-file tests for the plain runner and for mode; one command-text property used in three places; solution selector counts defined; --include-transitive form covered; empty or unclosed lite block is an error naming lite-gate.md.
Rechecks: plan=1 implementation=0
Branch: feature/package-update-plan
Worktree: F:\source\McpBridge-wt\format-fix

## Units

### Unit 1: Planner: step kinds, modes, substitution, solutions and opt-out
Status: pending

- [ ] GateStep gets a Kind: Command, PackageUpdate, or a tool kind for each lite-gate.md MCP check. One command-text property feeds GateRunner, gate_plan and the result. PackageUpdate has a solution, name, tool, command text, AllowFailure false. Never built from gate-line text.
- [ ] Mode is lite or full, case-insensitive; empty or omitted is full; unknown returns ok false and runs nothing. Tests use different lite and full blocks, each writing its own marker, asserting exact step lists and markers.
- [ ] Both lite paths (block present, or no block with the detected-stack subset) insert the update step at index 0. The lite-gate.md block lists exact commands per stack; the subset per stack (dotnet, npm, pip, go, cargo) is asserted exactly. Empty or unclosed lite block is an error naming lite-gate.md.
- [ ] Full steps come from full-gate.md or DetectStack. Substitution applies to both. The no-stack check runs after update steps are added.
- [ ] Substitution removes every dotnet list package --outdated and dotnet package list --outdated line (with or without !, matched on tokens, including --include-transitive and a solution between list and package). Keep cases: --vulnerable, --deprecated, plain dotnet list package, pip --outdated. An opted-out repo loses the outdated line with no replacement. Assert the whole ordered list.
- [ ] Solution selector, one for both paths: root only. More than one .slnx, or more than one .sln, throws InvalidOperationException; one .slnx wins over one .sln; .slnf and .slnLaunch ignored; subfolders not picked. Tests for each count combination.
- [ ] Submodules from .gitmodules, nested ones deduped by URL (root checkout wins). Root is normalised once and used for everything. Tests: root then submodules in order; uninitialised or empty submodule; no solution in a submodule; root with no solution but a submodule with one; none anywhere gives no step. Each updated solution gets build and test steps in its own repo.
- [ ] Opt-out: packageUpdates in .aidevhelpers/repo-rules.json, read from the root; a submodule's .git file does not stop the walk to the superproject. Superproject false turns off its submodules; a submodule may set true. Malformed file or non-boolean value: default on with a warning. Plan returns steps and warnings; gate_plan and gate_run return warnings. Tests for each case, a subfolder run, and a bad submodule value inheriting the parent.
- [ ] Plain command runner fails a non-Command kind without launching; marker-file test asserts nonzero exit and no marker.
- [ ] Required commands: outdated entries dropped from missingRequiredCommands; computed for full mode only. Tests.
- [ ] Edit full-gate.md, lite-gate.md (new block; lines 5-6, 30-35, 40), full-gate.md lines 46-47, gate_plan and gate_run Description attributes, GatePlanner doc comments, mcp-tools.md lines 121-122, GateHelper SKILL.md.
- [ ] Update tools.snapshot.json, hardcoded-strings-allowlist.txt, GatePlannerTests expected names (DetectsDotnetAndNpmStacks, ReferenceFileWinsOverDetection), GateHelper SelfTest.md.
- [ ] Tests green. Unit stays unmerged until unit 4 is green.
