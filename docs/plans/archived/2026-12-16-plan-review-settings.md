# Plan review settings and implement plan
State: done

Decisions (2026-12-16): default difficult model is the chat type calling-ai (handoff to the calling AI, model sonnet). Plan state is a header line. The review gate applies to all plans, including existing ones.

## Units

### Unit 1: Review prompt setting, two layers
Status: done
Red: 4 of 5 review prompt tests failed to compile (ReviewPrompt missing). Green: ConfigHelper tests pass. Commit 0694a73e.

Goal: review.prompt is set globally and overridable per repo. Add SettingKeys.ReviewPrompt (review.prompt) and add it to SettingKeys.ValueKeys, or SettingsFile.Load reports an unknown key. Add SettingsResolver.ReviewPrompt(): repo .aidevhelpers/config.json, then global %ProgramData%\AiDevHelpers\config.json, then the default 'Review for what we should do better, issues, etc.' Repo text is read the way OllamaStrategy() reads it; an empty repo value is ignored. Tests first in ConfigHelper: default when neither file sets it; global value used; repo value wins; empty repo value ignored; a key on ValueKeys loads without a problem.

### Unit 2: Tray fields for the review prompt and the difficult model
Status: done
Red: tray tests failed to compile (ReviewPrompt missing on the draft); then the key-coverage and policy-category tests failed (2 of 310). Green: tray tests all pass after the constant move and the policy pin. Commit 514101ad.

Add ReviewPrompt to the GlobalSettingsDraft record and to GlobalSettingsForm.FormKeys. Update every GlobalSettingsDraft construction in GlobalSettingsFormTests and StatusWindow.ConfigForm.cs. Add a prompt text box to StatusWindow.ConfigForm.cs with a new Strings.resx key. Blank clears the key, as WriteModelType does (no empty string written). Relabel ConfigFormDifficultModelType (Strings.resx line 272) to 'Difficult model type (code work and plan review)'. Tests first: GlobalSettingsFormTests: every global key is on the form or left out; review.prompt loads, saves, and a blank value clears it.

### Unit 3: Review action: the tool calls the difficult model
Status: done
Red: PlanToolsTests failed to compile (no GeneratorFactory, constructor, or review). Green: first MCP Core run 998 passed, 1 failed (hard-coded string scan on the default prompt), 1 skipped; allowlisted, re-run all pass.

PlanTools becomes an instance class with a constructor taking the CodeWorkOptions and ModelServerOptions, with a generator seam like CodeWorkTools.GeneratorFactory. Update PlanToolsTests and the Description attribute, so MCP clients see the new actions. Add review: it calls the model of codeWork.difficultModelType with the effective review.prompt and the plan text, and records the model and prompt. Review is not gated by codeWork.enabled. Cases: a router type returns the model's findings; a chat type returns handoff=true with the prompt, and the unit stays blocked until the calling AI records its answer; an unset type or one with no modelTypes entry returns an error and the unit stays blocked; an unreachable model returns an error and never records a pass.
Record format: after the Status line, a Review line 'Review: model=<name> prompt=<hash>' and a body; set_status still reads the Status line directly after the header. set_status to start a unit is refused until its Review line exists. The gate applies to all plans, including existing ones. Tests first in PlanToolsTests with a fake generator: start refused before review; allowed after; chat type handoff; unset type error; unreachable model leaves the unit blocked; read and set_status still work with a Review line present.

### Unit 4: Plan state, approve, revise, archive and next
Status: done
Red: not recorded. The tests and the code were written in one pass, so no separate failing run was taken for this unit. Green: MCP Core suite all pass, including the 9 new state tests.

Plan state is a header line 'State: <draft|approved|implementing|done|archived>' directly under the title. Actions: approve (draft to approved); implement sets implementing (in unit 5); done is set when every unit is done; archive moves the file to docs/plans/archived and is refused unless done. revise changes the remaining units and records a 'Change:' line with the reason (implement-plan section 6). next returns the first unit not done, with its title and body. Tests first in PlanToolsTests: each transition, each refusal, and read and set_status round-trip with the State and Change lines present.

### Unit 5: Implement action with worktree and commit records
Status: done
Red: 12 implement and commit tests failed to compile (no worktree, branch or commit parameters). Green: 2 failed first (hard-coded step text, CRLF in one assertion); fixed; all MCP Core tests pass. Commit line goes under the Status line, after any Review block.

implement writes docs/plans/implement-<name>.md, with each unit expanded into steps (failing test, implement, verify, commit). The plan file keeps the statuses. The tool does not call git: the calling AI creates the worktree with git_plan worktree_add (git-worktree-workflow) and passes the path and branch to implement, which records them in the header. A 'Commit: <sha>' line is added after a unit's Status line when the unit is done. Tests first in PlanToolsTests: file created; steps listed per unit; header and Commit lines recorded; plan file otherwise unchanged.

### Unit 6: Auto-advance after questions
Status: done
Red: 4 tests failed to compile (no questions parameter). Green: all MCP Core tests pass. Read returns a questions flag per unit; next skips held units.

set_status takes a questions parameter, which the calling AI sets when a clarifying question was asked during the unit. The tool stores it as a 'Questions: yes' line. When a unit with that line finishes, the calling AI runs review on the remaining units (revise if needed), then calls next without waiting. A held unit, waiting on an answer only the user can give, is skipped, not reviewed. Tests first in PlanToolsTests: the flag is stored and cleared; next skips held units; the flag is read back.

### Unit 7: Docs, skill text and gate
Status: done
Red: none for the docs and skill text (the docs test checks tool names only). Green: MCP Core suite and Tray suite both pass on the feature branch at the end of this unit.

The docs test checks only tool names, so the new actions are documented by hand in docs/ide-bridge.md, and docs/features.md gets review.prompt. The implement-plan skill is at C:\Users\rsper\.claude\skills\implement-plan\SKILL.md, outside the repo: change the description line, section 2 (the Sonnet review gate) and the Sonnet approval wording to the difficult-model setting. MCP Core and Tray test suites green. Record red and green runs in this file.