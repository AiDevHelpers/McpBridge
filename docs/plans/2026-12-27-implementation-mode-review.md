# Implementation-mode conversion and re-review loop
State: implementing
Change: Add a planner step after the implementation plan is approved: count its units and state the run as "do units first to last".
Change: Fold in unit 1 review: test-first order, named accessors and defaults, ValueKeys entries, limit parsing as text, and the limit scope answer (global with per-repo override).
Branch: feature/implementation-mode-review
Worktree: F:\source\McpBridge-wt\implementation-mode

## Units

### Unit 1: Settings keys and defaults
Status: pending

- [ ] Write tests first, run them and record the red run: default when unset; global value used when repo unset; whitespace repo value falls back to global; blank global gives the default; each prompt reads its own key (distinct values); keys load without unknown-key problems; SetText round-trips; limit accepts 1 and 10; limit 0, 11, "abc", "-1", "4.5" and blank give 4; a valid non-default global limit is used; a valid repo limit wins; an invalid repo limit falls back to the global one.
- [ ] Add SettingKeys: plan.implementationPrompt and plan.implementationReviewPrompt (text, global with repo override), plan.reviewRecheckLimit (text, global with repo override, parsed as an integer 1 to 10). Add all three to SettingKeys.ValueKeys; keep them out of the bool Defaults dictionary.
- [ ] Store the limit as text, like plan.maxConcurrentUnits, so a JSON number is read as the same value. Put Min=1, Max=10, Default=4 and Parse in one ConfigHelper class shared by tray and server.
- [ ] Add public constants DefaultImplementationPrompt and DefaultImplementationReviewPrompt in SettingsResolver, with accessors ImplementationPrompt(), ImplementationReviewPrompt() and ReviewRecheckLimit(). Both default texts must be non-blank, differ from each other and from DefaultReviewPrompt; write them out in this unit.
- [ ] Until unit 2 lands, list the three keys in GlobalSettingsForm NotOnForm so the Tray key test passes.
- [ ] Lite gate green, commit.

### Unit 2: Tray Config page controls
Status: pending

- [ ] Write form tests first and record the red run: load shows defaults; unchanged save writes nothing; dropdown saves the chosen value; the three keys move from NotOnForm to FormKeys.
- [ ] Add two multi-line text boxes for the implementation and implementation-review prompts, showing the default when unset and saving nothing when unchanged.
- [ ] Add a dropdown of 1 to 10 for the re-review limit, default 4, saved only when changed.
- [ ] Lite gate green, commit.

### Unit 3: Convert approved plan to implementation plan
Status: pending

- [ ] Write tests first with a fake difficult model and record the red run: conversion request carries the prompt; reply is saved; refusal leaves the plan unchanged; the reply has countable units.
- [ ] After plan approve, send the approved plan with plan.implementationPrompt to the difficult model and save the reply as the implementation plan steps.
- [ ] Keep the existing implement action as the writer of docs/plans/implement-<name>.md; the conversion output feeds it.
- [ ] Lite gate green, commit.

### Unit 4: Planner step: unit count and run range
Status: pending

- [ ] Write tests first and record the red run: a plan with N units reports 1 to N; a plan with no units is refused; the count is read from the file and not from the chat.
- [ ] When the implementation plan is approved, count its units from the saved steps file.
- [ ] Report the run as "do units 1 to N", where N is that count, and start only when the person says so.
- [ ] Lite gate green, commit.

### Unit 5: Review loop with re-review limit
Status: pending

- [ ] Write tests first and record the red run: re-review touches only changed units; stops at the limit; asks after the limit; hard questions stop the loop.
- [ ] Run the review of the plan (stage 1) and of the implementation plan (stage 2) with plan.implementationReviewPrompt for stage 2.
- [ ] For each finding, fold it into the plan. For each question, answer it yourself when it is easy; stop and ask the person in chat when it is hard, then fold in the answer.
- [ ] After changes, automatically re-review only the changed sections, up to ReviewRecheckLimit() passes per stage.
- [ ] When the limit is reached, ask the person in chat whether to continue looping; do not continue without a yes.
- [ ] Lite gate green, commit.

### Unit 6: Docs and full gate
Status: pending

- [ ] Update docs/features.md with the two prompts, the re-review limit (global with per-repo override), the planner step and the loop behaviour.
- [ ] Run the full gate before any PR to dev or main.
- [ ] Merge the finished branch into local wip without a PR; do not push wip.
