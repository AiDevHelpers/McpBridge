# Implementation-mode conversion and re-review loop
State: archived
Change: Add a planner step after the implementation plan is approved: count its units and state the run as "do units first to last".
Change: Fold in unit 1 review: test-first order, named accessors and defaults, ValueKeys entries, limit parsing as text, and the limit scope answer (global with per-repo override).
Change: Fold in the second unit 1 review: JSON numbers are ignored (not read), per-layer TryParse, pinned fallback values, repo-wins and null-path tests, literal key names in tests, whitespace trim, allowlist entries for the new default texts, and the default implementation prompt must ask for the unit heading format PlanDocument parses.
Change: Fold in the unit 1 review: the default implementation prompt quotes the full PlanDocument format (## Units, ### Unit N: Title from 1, Status: pending line, - [ ] steps) and is proven by an MCP Core round-trip through PlanDocument.Read; limit inputs +5, -1, 5.0 with global 7 give 7; the limit parser is named PlanRechecks with Min/Max/Default asserted.
Change: Review questions become a form: each question is asked as a multiple-choice or short-answer form item, the answers are merged into the plan, changed sections are re-reviewed if needed, and the run then moves to the next step automatically. Hard stops and the re-review limit still apply.
Branch: feature/implementation-mode-review
Worktree: F:\source\McpBridge-wt\implementation-mode

## Units

### Unit 1: Settings keys and defaults
Status: done
Commit: c5fcfeb9

- [ ] Write tests first, using literal key names in the test JSON (plan.implementationPrompt, plan.implementationReviewPrompt, plan.reviewRecheckLimit), and record the red run. Cover: default when unset; global used when repo unset; whitespace repo prompt falls back to global; blank global gives the default; repo and global both set, repo wins (each prompt); each prompt reads its own key (distinct values); keys load without unknown-key problems; SetText round-trips; the two default texts are non-blank and differ from each other and from DefaultReviewPrompt; a null repo path returns the global value.
- [ ] Limit tests, pinned: global "7" with repo unset gives 7; repo "4" with global "7" gives 4; repo "0", "11", "abc", "+5", "-1", "5.0" and blank with global "7" give 7; " 5 " is trimmed to 5; 1 and 10 are accepted; a global "0" or "abc" gives 4; a JSON number (global 6) is ignored and gives 4; a repo JSON number 6 with global "7" gives 7.
- [ ] Add SettingKeys: plan.implementationPrompt and plan.implementationReviewPrompt (text, global with repo override), plan.reviewRecheckLimit (text, global with repo override, read as a string, trimmed, parsed as an integer 1 to 10 with NumberStyles.None). Add all three to SettingKeys.ValueKeys; keep them out of the bool Defaults dictionary.
- [ ] Name the limit parser class PlanRechecks, beside PlanConcurrency in ConfigHelper: Min=1, Max=10, Default=4 and TryParse returning int?. A repo value is used only when it parses, else the global value when it parses, else 4. Test Min, Max and Default as PlanConcurrencyTests does. Shared by tray and server.
- [ ] Add public constants DefaultImplementationPrompt and DefaultImplementationReviewPrompt in SettingsResolver, with accessors ImplementationPrompt(), ImplementationReviewPrompt() and ReviewRecheckLimit(). The implementation prompt quotes the full PlanDocument format: a ## Units heading, then ### Unit N: Title numbered from 1, a Status: pending line directly under each unit heading, and - [ ] step lines. Read PlanDocument.cs first and match it exactly.
- [ ] Add an MCP Core test: take the example unit block from DefaultImplementationPrompt, substitute a number and a title, write it under docs/plans in a temp repo, and assert PlanDocument.Read returns that unit with status pending and at least one step.
- [ ] Add both new default texts to src\MCP\Core\tests\Tools\hardcoded-strings-allowlist.txt, each with a reason comment, as DefaultReviewPrompt has.
- [ ] Until unit 2 lands, list the three keys in GlobalSettingsForm NotOnForm so the Tray key test passes.
- [ ] Gate: ConfigHelper tests, MCP Core tests and Tray tests green. Lite gate green, commit.

### Unit 2: Tray Config page controls
Status: done
Commit: 56440da8

- [ ] Write form tests first and record the red run: load shows defaults; unchanged save writes nothing; dropdown saves the chosen value; the three keys move from NotOnForm to FormKeys.
- [ ] Add two multi-line text boxes for the implementation and implementation-review prompts, showing the default when unset and saving nothing when unchanged.
- [ ] Add a dropdown of 1 to 10 for the re-review limit, default 4 (from PlanRechecks), saved only when changed.
- [ ] Lite gate green, commit.

### Unit 3: Convert approved plan to implementation plan
Status: done
Commit: 3f7d9234

- [ ] Write tests first with a fake difficult model and record the red run: conversion request carries the prompt; reply is saved; refusal leaves the plan unchanged; the reply has countable units.
- [ ] After plan approve, send the approved plan with plan.implementationPrompt to the difficult model and save the reply as the implementation plan steps.
- [ ] Keep the existing implement action as the writer of docs/plans/implement-<name>.md; the conversion output feeds it.
- [ ] Lite gate green, commit.

### Unit 4: Planner step: unit count and run range
Status: done
Commit: b97f1431

- [ ] Write tests first and record the red run: a plan with N units reports 1 to N; a plan with no units is refused; the count is read from the file and not from the chat.
- [ ] When the implementation plan is approved, count its units from the saved steps file.
- [ ] Report the run as "do units 1 to N", where N is that count, and start only when the person says so.
- [ ] Lite gate green, commit.

### Unit 5: Review loop with forms and re-review limit
Status: done
Commit: fb1aa505

- [ ] Write tests first and record the red run: re-review touches only changed units; stops at ReviewRecheckLimit() passes per stage; asks the person after the limit; a hard question stops the loop; an easy question is answered and folded in without a stop.
- [ ] Run the review of the plan (stage 1) and of the implementation plan (stage 2). Stage 2 uses plan.implementationReviewPrompt; the review request is built from the template, so findings come back in the format the parser reads.
- [ ] For each finding, fold it into the plan.
- [ ] For each question, put it to the person as a form item: a choice list when the review gives options, otherwise a short text answer. Ask all questions of a pass in one form. Easy questions the plan or code already answers are answered by the review and need no form.
- [ ] Merge the form answers into the plan's units, then re-review only the changed sections, up to ReviewRecheckLimit() passes per stage.
- [ ] When the re-review passes are used up, ask the person in chat whether to continue looping; do not continue without a yes.
- [ ] When a stage has no open findings or questions, move to the next step of the plan automatically; do not wait for a go-ahead.
- [ ] Lite gate green, commit.

### Unit 6: Docs and full gate
Status: done
Commit: 6155952d

- [ ] Update docs/features.md with the two prompts, the re-review limit (global with per-repo override), the planner step, the form-based questions and the loop behaviour.
- [ ] Run the full gate before any PR to dev or main.
- [ ] Merge the finished branch into local wip without a PR; do not push wip.
