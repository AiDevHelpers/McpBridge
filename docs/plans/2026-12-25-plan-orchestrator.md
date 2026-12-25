# Plan orchestrator: Haiku per unit, difficult-model help, local merge each unit
State: implementing
Change: Fold in the Sonnet review: testable option binding, tool snapshot, tracked hook source, rules repo symlinks, router takeover, merge target, loop details and the end-to-end setup.
Change: User request 2026-12-25: the review asks which units can run at the same time, a tray dropdown sets 1 to 8 concurrent plan units (default 4), and that many orchestrators run at once, each in its own worktree without asking.
Branch: feat/plan-orchestrator
Worktree: F:\source\McpBridge-wt\plan-orchestrator

## Units

### Unit 1: Setting plan.orchestratorModelType and its tray field
Status: done
Review: model=sonnet prompt=25eac36dd14f
All folded in: [medium] option binding was not testable -- Apply(SettingsResolver) methods; [low] no culture resx files -- text corrected; [low] worktree behind wip -- merge first.
Commit: 6dab1d68

Add the plan-orchestrator model setting beside the difficult code model. First merge the current local wip into this branch and init the submodules it needs.

Tests first:
- GlobalSettingsFormTests: the form loads and saves plan.orchestratorModelType; a blank value clears the key. Every_global_setting_is_on_the_form_or_listed_as_left_out fails until the key is on the form, so key and form land together.
- src/MCP/Core/tests/Tools/PlanOrchestratorDefaultTests: the default type is plan-orchestrator; the built-in model type plan-orchestrator is target chat, model haiku (the alias, so always the latest Haiku).
- Binding, through a method that takes a SettingsResolver on a temp file: the key plan.orchestratorModelType reaches PlanOptions, and a modelServer.modelTypes entry named plan-orchestrator overrides the built-in one.

Files: src/Helpers/ConfigHelper/src/Settings/SettingKeys.cs (const PlanOrchestratorModelType, in ValueKeys, global only); new src/MCP/Core/src/PlanOptions.cs (default plan-orchestrator, and an Apply(SettingsResolver) method); src/MCP/Core/src/ModelServerOptions.cs (built-in type, and an Apply(SettingsResolver) method for the model types); src/MCP/Core/src/McpServiceCollectionExtensions.cs (both Configure calls use Apply); src/Tray/Tray/src/GlobalSettingsForm.cs; src/Tray/Tray/src/StatusWindow.ConfigForm.cs (field under the difficult model); src/Tray/Tray/src/Resources/Strings.resx (only a neutral file exists); docs/features.md.

Done when: the new tests and the existing form tests pass, resx and localization checks are clean, and the lite gate is green.

### Unit 2: Plan tool names the orchestrator and answers its questions
Status: in progress
Review: model=sonnet prompt=085a179d3d36
Unit text unchanged since its review. All folded in: [high] tool golden snapshot missing -- added; [medium] DocsMatchCodeTests does not cover consult -- check the row by hand; [low] missing tests -- added.

Depends on unit 1. The plan tool tells the calling AI which model runs a unit, and gives a stuck orchestrator a route to the difficult model.

Tests first, in PlanToolsTests (its Tools helper is the only other constructor call):
- next and implement return orchestrator {modelType, model}.
- implement with an unset, unknown or router-target orchestrator type fails with a clear error and writes no file: a router model has no tools, so it cannot run a unit. next reports the same error in orchestratorError and still returns the unit.
- New action consult (unit, question): resolves codeWork.difficultModelType. A router type returns the model's answer, and its request holds the unit title, unit body and question; a chat type returns handoff true with the model and the same prompt. A blank question, a missing unit, an unset type, an unreachable model and a blank router reply are errors.
- consult leaves the plan file byte for byte unchanged.
- The implement file has, per unit after the commit step, a step to merge into the main checkout and push the unit's branch without asking, never into main, dev or a protected branch.

Files: src/MCP/Core/src/PlanTools.cs (IOptions<PlanOptions>; type resolution shared by Review and consult; optional question parameter at the end; Description text and the stale action list); src/MCP/Core/src/Resources/Strings.resx; the tool golden snapshot tools.snapshot.json, regenerated with UPDATE_TOOL_SNAPSHOT=1 and its diff checked; the tray label of the difficult model (add plan questions); docs/ide-bridge.md plan row, checked by hand because DocsMatchCodeTests only checks tool names; docs/features.md.

The tool does not run git and does not start agents; the calling AI does both.

Done when: the new and existing plan tests, the snapshot test and DocsMatchCodeTests pass, and the lite gate is green.

### Unit 3: Setting plan.maxConcurrentUnits and its tray dropdown
Status: pending

Depends on unit 2 (same resx, docs and option files). Add the setting for how many plan units may run at the same time.

Tests first:
- GlobalSettingsFormTests: a missing file loads 4; a saved value 1 to 8 is read back; Save refuses 0 and 9 before it writes anything; a stored value that is not a whole number from 1 to 8 loads as 4.
- PlanOptions tests: MaxConcurrentUnits defaults to 4; Apply reads plan.maxConcurrentUnits; a value outside 1 to 8 or not a number keeps 4.

The value is stored as text, like the other value keys. The range, the default and the parse live in one place in ConfigHelper, used by both the tray and the server.

Files: src/Helpers/ConfigHelper/src/Settings/SettingKeys.cs (const PlanMaxConcurrentUnits, in ValueKeys, global only) and a small PlanConcurrency class beside it (Min 1, Max 8, Default 4, Parse); src/MCP/Core/src/PlanOptions.cs; src/Tray/Tray/src/GlobalSettingsForm.cs; src/Tray/Tray/src/StatusWindow.ConfigForm.cs (a dropdown of 1 to 8 through ChoiceBox, under the orchestrator model); src/Tray/Tray/src/Resources/Strings.resx (label: Concurrent plan units (1 to 8)); docs/features.md.

Done when: the new and existing tests pass and the lite gate is green.

### Unit 4: Review asks what can run concurrently, and next returns every unit that is ready
Status: pending

Depends on unit 3. The per-unit review stays as it is: its request carries only that unit. The question which units can run at the same time needs all of them, so it is one extra review of the whole plan.

Tool behaviour:
- review with unit 0 is the concurrency review, on codeWork.difficultModelType like any review. The request holds the number, title and body of every unit and asks, for each unit, which other units must be finished first. A unit depends on another when it needs its result, or when both change the same file. The reply is JSON only: an array of {unit, dependsOn: [numbers]}.
- A router type's reply is parsed and recorded; a chat type returns the handoff prompt, and the calling AI sends the JSON back in findings. A Markdown code fence around the JSON is accepted.
- Recording writes one line per unit under its status: Depends: none or Depends: 1, 2. The reply is refused, and nothing is written, when a unit that is not done is missing, a number is unknown, a unit depends on itself, or the dependencies form a cycle.
- Depends lines are plan metadata: they are not part of the unit body or the review hash, and revise drops them for the units it replaces.
- next keeps its present fields and adds maxConcurrent, running (the numbers in progress) and ready: every pending unit whose dependencies are all done, in order, with number, title and body, at most maxConcurrent minus running. A unit with no Depends line depends on every unit before it, so a plan without this review runs in order. A held dependency is not done.
- implement returns concurrencyReviewed true or false and maxConcurrent.
- set_status in progress is refused when maxConcurrent units are already in progress, or when a dependency is not done; the error names which.

Tests first, in PlanToolsTests: the handoff request holds every unit; recording and re-recording Depends lines; each refusal above, with the file unchanged; a fenced reply; the review hash unchanged by a Depends line; ready for a diamond of four units as they finish; ready capped by the limit and by running units; the sequential default without a review; set_status refused at the limit and on an unfinished dependency; revise dropping the lines.

Files: src/MCP/Core/src/PlanTools.cs; src/MCP/Core/src/Resources/Strings.resx; tools.snapshot.json; docs/ide-bridge.md; docs/features.md.

Done when: the new and existing plan tests, the snapshot test and DocsMatchCodeTests pass, and the lite gate is green.

### Unit 5: Skill and rules: orchestrate, run units side by side, escalate, merge without asking
Status: pending

Depends on unit 4. The main chat makes these edits, not a subagent. Already done with unit 1: the hook change in .claude/hooks/worktree-check.js with its test, installed to ~/.claude/hooks; the approved-plan exception in claude_rules docs/subagent-model-selection.md; the pointer in CLAUDE.md, left uncommitted beside earlier edits that are not from this plan.

~/.claude/skills/make-plan/SKILL.md: section 3 also runs the concurrency review (review with unit 0) after the unit reviews.

~/.claude/skills/implement-plan/SKILL.md (outside git; file_edit keeps a backup):
- Start: read the main checkout's branch once (git_status). If wip exists it is the only merge target. If wip exists but another branch is checked out, or if no wip exists and the checkout is on main, dev, a protected branch (protectedBranches in .aidevhelpers/repo-rules.json, or the default branch) or a detached HEAD, ask once at plan start whether to change the main checkout, naming the branch proposed. On no, units push their own branch only. Never merge into main, dev or a protected branch this way. Never switch the main checkout without that yes or while it has uncommitted changes.
- Run the concurrency review if implement says it is missing.
- Work: call next, and start one fresh orchestrator subagent for each unit in ready, on the returned model, all in the background and up to maxConcurrent at once. After each unit is merged, call next again and start what became ready.
- Each running unit has its own worktree and branch, cut from the merge target (secondWorktreeApproved true: the user gave a standing yes on 2026-12-25 for worktrees inside an approved plan, up to the limit). With one unit at a time, the plan's worktree is used. The plan file is changed only in the plan's own worktree, by the main chat.
- The orchestrator's prompt holds the unit body, the review findings, its one worktree path, the checks, and the escalation rule. It does the red run, the code and the checks, and does not commit, merge, push or edit the plan. The main chat checks diff, build and tests itself, and the git status of the main checkout.
- Units are merged one at a time. When the target moved since the unit's branch was cut, merge the target into the unit's branch and rerun its checks before merging it.
- After the merge, remove the unit's worktree when it is clean.
- Escalation: as decided. Stuck means unclear text, the same check failing twice, or a result that contradicts the plan. Consult first; if still stuck, the difficult model does that one step (a router type supplies the content and the main chat applies it), then work returns to the orchestrator model. The other running units go on. If the difficult model is stuck too, ask the user.
- End of each unit, without asking: commit, set_status done, merge into the target, push the unit's branch. Conflict: merge_abort, merge the target into the unit's branch, resolve, recheck, merge again. Never stash or discard uncommitted changes in the main checkout.
- Finish: push wip once, when the whole plan is done.

claude_rules docs/subagent-model-selection.md: the exception says one orchestrator per running unit, up to plan.maxConcurrentUnits. ~/.claude/skills/git-worktree-workflow/SKILL.md: one line with the standing yes for extra worktrees inside an approved plan.

Done when: the three skills, the rules doc and the hook agree with each other and with the tool, and none of them asks before a unit merge or a unit worktree.

### Unit 6: Check it end to end from wip
Status: pending

Depends on units 1 to 5, all merged into local wip. Build and install the MCP server and the tray from wip by the repo's normal route. An elevated script needs the user's yes in chat first, and so does stopping server processes that other chats use. Options are read when the server starts, so a settings change needs a server restart and a new session.

Checks:
- Tray Config page: the orchestrator model field and the 1 to 8 dropdown (showing 4) are there, save to the global settings file, and clearing the model field removes its key.
- Through the new server build: plan next returns model haiku, maxConcurrent 4 and ready; consult returns a handoff to sonnet; a router-target orchestrator type (the existing draft type) is refused by implement. Back up C:\ProgramData\AiDevHelpers\config.json first and restore it after.
- A throwaway plan in a scratch repo under F:\scratch with wip checked out: three units, two independent and one that depends on both. The two run at the same time on Haiku orchestrators in their own worktrees, the third starts only after both are merged; one unit's text contradicts its given test, so it must trigger consult; every unit ends with a local merge into wip and no question. The scratch repo has no remote, so the push is skipped there. The user's approval of this plan covers the throwaway plan.
- The same scratch repo with main checked out: one question at plan start, no merge into main. This needs the user's answer.

Record each result in this unit; mark anything that could not run as NOT RUN with the reason. Record tool gaps in dogfood.md.

Done when: every check has a recorded result and any failure is fixed with a regression test or reported.
