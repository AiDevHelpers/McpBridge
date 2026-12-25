# Plan orchestrator: Haiku per unit, difficult-model help, local merge each unit
State: implementing
Change: Fold in the Sonnet review: testable option binding, tool snapshot, tracked hook source, rules repo symlinks, router takeover, merge target, loop details and the end-to-end setup.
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
All folded in: [high] tool golden snapshot missing -- added; [medium] DocsMatchCodeTests does not cover consult -- check the row by hand; [low] missing tests for orchestratorError, router request content, blank reply -- added.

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

### Unit 3: Skill, rules and hook: orchestrate, escalate, merge without asking
Status: pending
Review: model=sonnet prompt=a762f548b6df
All folded in: [high] hook source is tracked in the repo -- edit there and install; [high] rules files are symlinks into claude_rules with other uncommitted edits -- leave those alone; [high] a router model cannot take over -- main chat applies its content; [high] merge target must be wip -- fixed; [medium] unenforced path limit, tier exception, loop details, status commit, wip push, conflicting bullets -- fixed.

Depends on unit 2. The main chat makes these edits, not a subagent. Use the instruction-placement skill first.

Hook, tracked in this repo: .claude/hooks/worktree-check.js, copied to ~/.claude/hooks by scripts/install-hooks.js. Test first with node --test beside the existing hook tests: the worktree context allows merging a finished branch or plan unit into local wip without asking, and no longer says when the user asks. Edit the repo file, then install from it. plan-intercept.js adds the same context, so it shows twice; that is known and not changed here.

~/.claude/skills/implement-plan/SKILL.md (a real file outside git; keep a dated copy under F:\scratch):
- Start: read the main checkout's branch once (git_status). If wip exists it is the only merge target. If wip exists but another branch is checked out, or if no wip exists and the checkout is on main, dev, a protected branch (protectedBranches in .aidevhelpers/repo-rules.json, or the default branch) or a detached HEAD, ask once at plan start whether to change the main checkout, naming the branch proposed. On no, units push their own branch only. Never merge into main, dev or a protected branch this way. Never switch the main checkout without that yes or while it has uncommitted changes.
- Work, replacing the bullets Use Haiku subagents for small or isolated files and Merge and push follow the rules: one fresh subagent per unit as orchestrator, on the model next returned. Its prompt holds the unit body, the review findings, the one worktree path it may edit, the checks, and the escalation rule. It writes the failing test, records the red run, implements, runs the checks and reports. It does not commit, merge or push. No hook enforces its path limit for file_edit, so the main chat also checks git status of the main checkout.
- The main chat checks the diff, build and tests itself, then commits, calls set_status done with the commit, and commits that plan change before it merges.
- Escalation, no approval needed: confused means the unit text is unclear, the same check fails twice (the planned red run does not count), or the result contradicts the plan. The orchestrator stops and returns its question with what it tried. The main chat calls plan consult (for a handoff, a read-only subagent on the returned model) and sends the answer to the same orchestrator with SendMessage, or to a fresh one if that is unavailable. Still stuck on that step: the difficult model does that one step of the implement file. A chat type does it as a subagent with write access to the worktree; a router type has no tools, so it returns the exact content and the main chat applies it. When the step is done, work returns to the orchestrator model. If the difficult model is stuck too, set questions true, ask the user, and go on with units that do not depend on it. A question about a user decision goes straight to the user.
- End of each unit, without asking: merge into the target in the main checkout (git_plan, git_confirm) and push the unit's own branch. On a conflict: merge_abort, merge the target into the unit's branch in the worktree, resolve, rerun the checks, merge again. If uncommitted changes in the main checkout block the merge, never stash or discard them: say so in one line, keep the pushed branch, retry after the next unit.
- Finish: push wip once, when the whole plan is done.

C:\Users\rsper\claude_rules (git repo; ~/.claude/CLAUDE.md and ~/.claude/docs/subagent-model-selection.md are symlinks into it, so edit the real files):
- docs/subagent-model-selection.md: a standing approval for the unit orchestrator (writes in its worktree, whatever the task's tier), for consult answers and for the one-step takeover with writes, all inside an approved plan. The retry rule stays for other work. Commit this file on the branch checked out there and push it.
- CLAUDE.md: a few words in the Subagents line that point at that exception. This file already has uncommitted changes that are not from this plan: leave them, do not commit the file, and tell the user.

Done when: node --test passes, the installed hook equals the repo file, both symlinks still resolve, and no text in the skill, rules or hook still asks before a unit merge.

### Unit 4: Check it end to end from wip
Status: pending
Review: model=sonnet prompt=5e70b1aa12f4
All folded in: [medium] options are read at server start and servers lock outputs -- restart steps added; [medium] real global config is edited -- back up and restore; [medium] confusion must be forced and user steps listed -- done; [low] scratch worktree location -- stated.

Depends on units 1 to 3, all merged into local wip. Build and install the MCP server and the tray from wip by the repo's normal route. An elevated script needs the user's yes in chat first, and so does stopping server processes that other chats use. Options are read when the server starts, so a settings change needs a server restart and a new session.

Checks:
- Tray Config page: the new field shows, saves plan.orchestratorModelType to the global settings file, and clearing it removes the key.
- Through the new server build: plan next returns model haiku; consult returns a handoff to sonnet; a router-target orchestrator type (the existing draft type) is refused by implement. Back up C:\ProgramData\AiDevHelpers\config.json first and restore it after.
- A two-unit throwaway plan in a scratch repo under F:\scratch with wip checked out and its unit worktree beside it: each unit runs on a Haiku orchestrator; one unit's text contradicts its given test, so it must trigger consult; each unit ends with a local merge into wip and no question. The scratch repo has no remote, so the push is skipped there. The user's approval of this plan covers the throwaway plan.
- The same scratch repo with main checked out: one question at plan start, no merge into main. This needs the user's answer.

Record each result in this unit; mark anything that could not run as NOT RUN with the reason. Record tool gaps in dogfood.md.

Done when: every check has a recorded result and any failure is fixed with a regression test or reported.
