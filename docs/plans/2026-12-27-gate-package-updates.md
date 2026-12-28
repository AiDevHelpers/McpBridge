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
Change: Pass 4 review (01141de8) folded in, with the user's choice to keep looping past the limit. Covers annotation so wrappers can declare coverage (this repo's gate-build.ps1 covers AiDevHelpers.slnx); ForEachChanged expansion is a pure function in unit 1 with injected changed-files and affected-tests providers; changed-file to project mapping rules defined per case; per-path command override for the Installer folder; tool-line placeholders {root}, {file}, {project} with include and exclude globs; per-tool fail rules; foreach uses dotnet test with Category!=Tpm; the provider recurses into submodules; the two existing test expectations updated; .gitignore negation; per-submodule selector; a rewrite keeps a bad value; full mode never calls the provider. Units 2 to 6 unchanged.
Rechecks: plan=4 implementation=0
Branch: feature/package-update-plan
Worktree: F:\source\McpBridge-wt\format-fix

## Units

### Unit 1: Planner: step kinds, modes, substitution, solutions and opt-out
Status: pending
Review: model=sonnet prompt=0ea7ead4c7f1
[high] A clean-tree lite run is the only lite run that updates packages, yet changed files are empty, so every foreach and if-changed line is false and nothing verifies the updates. Define lite verify steps for updated solutions, planned with the update step, and assert the exact list. [high] Coverage counts any path-qualified dotnet line naming the solution, dropping the verb rule. dotnet format AiDevHelpers.slnx would cover the root. Count coverage per verb (build and test separately; format, list and clean never count) and say what a covers annotation covers. Add format-only, list-only, build-only and test-only tests. [high] The covers annotation on the command line binds covers as the Configuration parameter of gate-build.ps1. Put it on a preceding comment line (# covers: AiDevHelpers.slnx), which the old parser ignores, and assert the step's Arguments and command text exclude it. [high] The exact lite list and change condition per stack (npm, pip, go, cargo) for a repo with no lite block are not written. [high] The real tool runner (lint_check, resx_check, project_audit and the rest in MCP Core), the real affected-tests provider, and their wiring into gate_plan and gate_run have no unit. Add them with a test through GateTools. [medium] The lite block grammar is not written: no syntax for foreach, if changed scope, include and exclude globs, the per-path override or the known-tool list, and {project} is not defined as file or folder. Put the grammar, the tool list and the new lite-gate.md block in the plan. [medium] string_scan has no pass or fail rule. State it and test it. [medium] The per-path MSBuild override has no declared source; hardcoding the Installer folder in the planner is wrong. Declare the override in the lite-gate.md block, build with MSBuild then dotnet test --no-build, and test both projects. [medium] Nearest project file does not name the extensions that count. The VS Code folders have .esproj and .csproj files that would get dotnet build on a .ts change. Name the project types, test a .ts change, and add Directory.Build.targets, global.json and nuget.config to the select-all rules. [medium] Precedence between a superproject false and a submodule true is not stated. The user chose inherit. State it and test parent false with child true. [medium] The selector throws for two root solutions even when the repo is opted out or full-gate.md is explicit. Skip selection when opted out and test it. [medium] The uncommitted GatePlannerTests.cs expects no verify steps in ReferenceOutdatedLineInAnyVerbOrder and ReferenceVulnerableAndPlainList. Expect the build and test steps in both. [medium] The warn-when-ignored item needs git and no seam is planned. Add an injected ignore check and test ignored, tracked and not-ignored. [low] A reference file whose only line is the outdated one, in a repo with no solution or opted out, ends with zero steps, and it is undefined whether that is MissingGateBlock or nothing to run. Check for an empty block before removal, report nothing to run, and test it. [low] Submodule change tests only check that a condition is true. Assert exact root-relative paths and a foreach expansion for a submodule file. [low] The full-mode never-calls-provider test throws only from the changed-files provider. Make the affected-tests provider throw too. QUESTION: If a superproject sets packageUpdates false and a submodule sets true, does the submodule update?

- [ ] GateStep kinds: Command, PackageUpdate, Tool (tool: lines), ForEachChanged (expanded by a pure function). Every step has a WorkingDirectory and one command-text property feeding GateRunner, gate_plan and the result.
- [ ] ForEachChanged expansion is a pure function taking changed files, a project map and affected test projects, all injected. Rules: nearest project file up the tree; a deleted or renamed file counts as changed; Directory.Build.props and Directory.Packages.props changes select every project under them; a file owned by no project is reported and ignored; a non-test project gets a build only, plus its affected tests. Tests per rule, including a changed source project that yields a different affected test project.
- [ ] Foreach lines run dotnet test with --filter Category!=Tpm. A per-path override runs MSBuild for src/Installers/Vs2026/Installer. Tests assert the exact command and filter.
- [ ] Tool lines take placeholders {root}, {file}, {project}, with per-file and per-project repetition and include and exclude globs. Tests assert substituted arguments exactly. Conditions lite-gate.md needs that are not expressible are listed as deliberately widened.
- [ ] Each known tool has a pass or fail rule: lint error, resx missing, localization placeholder-mismatch and audit error fail; unused and untranslated only report. Test each.
- [ ] Changed-files provider (working tree vs HEAD, including untracked) recurses into submodules. Tests: condition true, false, a change only inside a submodule, provider failure is an error. Full mode never calls the provider; a test uses a throwing provider.
- [ ] Mode: lite or full, case-insensitive; empty or omitted is full; unknown returns ok false and runs nothing. Tests use different lite and full blocks, each writing its own marker.
- [ ] lite-gate.md gets a machine-read gate block with Command, tool:, foreach and if-changed lines. Unknown tool names are errors. An empty or unclosed block is an error naming lite-gate.md. A repo with no lite block gets the update step plus foreach build and test over changed projects; assert the exact list per stack (dotnet, npm, pip, go, cargo).
- [ ] Full steps come from full-gate.md or DetectStack. A line may end with a covers annotation naming the solution it builds (for example pwsh -File scripts/gate-build.ps1 covers AiDevHelpers.slnx). A solution is covered when an annotation or a path-qualified dotnet line names it; wrappers without an annotation never count. Verify steps are added only for solutions selected for update, not opted out, and not covered. Tests: this repo's planned full list has no dotnet build AiDevHelpers.slnx; a path-qualified line; a wrapper with and without an annotation.
- [ ] Update step at index 0 in full mode whether or not an outdated line was removed; several update steps keep root-then-submodule order. Only when a solution is selected: npm-only, pip-only, go and cargo repos get no PackageUpdate step in either mode.
- [ ] Substitution removes every dotnet list package --outdated and dotnet package list --outdated line (with or without !, on tokens, including --include-transitive and a solution between list and package), as a theory over every removal form. Keep cases: --vulnerable, --deprecated, plain dotnet list package, pip --outdated. An opted-out repo loses the outdated line with no replacement. ReferenceOutdatedLineInAnyVerbOrder and ReferenceVulnerableAndPlainList are updated to the new expected lists. Assert the whole ordered list.
- [ ] Solution selector, root only: more than one .slnx, or more than one .sln, throws InvalidOperationException; one .slnx wins over one .sln; .slnf and .slnLaunch ignored; subfolders not picked. Tests cover two .slnx, two .sln, one .slnx plus two .sln, and the same error through Plan with a reference file. Every dotnet step names App.slnx. Each submodule gets the same selector; two solutions in a submodule is an error for that submodule, tested.
- [ ] Submodule-owned projects are excluded from the root update. The PackageUpdate step lists its owned and excluded projects; the test asserts both.
- [ ] Submodules come from .gitmodules, nested ones deduped by URL (root checkout wins). A folder counts as a submodule only if its parent's .gitmodules lists its path. Tests: root then submodules in order; uninitialised or empty submodule; no solution in a submodule; root with no solution but a submodule with one; none anywhere gives no step; a linked worktree nested in a repo with false is not a submodule.
- [ ] Root is normalised once: the repo root when found, else the given folder. Plan returns it and GateTools passes it to GateRunner. Tests with temp roots that have no .git.
- [ ] Opt-out: packageUpdates in .aidevhelpers/repo-rules.json at the root, resolved through parents whose .gitmodules lists the path. A superproject false turns off its submodules; a submodule may set true. RepoRulesFile.Read warns on valid JSON that is not an object (test []); packageUpdates is written in Write only when non-null, so a rewrite keeps a bad value (test it); IsEmpty includes it; round-trip test. Non-boolean values and malformed files: default on with a warning. Plan returns steps and warnings; gate_plan and gate_run return warnings.
- [ ] .gitignore: add !.aidevhelpers/repo-rules.json in this unit. Plan warns when the file holding packageUpdates is ignored. Test the warning.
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
