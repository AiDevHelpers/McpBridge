# Implementation-mode conversion and re-review loop
State: implementing
Change: Add a planner step after the implementation plan is approved: count its units and state the run as "do units first to last".
Change: Fold in unit 1 review: test-first order, named accessors and defaults, ValueKeys entries, limit parsing as text, and the limit scope answer (global with per-repo override).
Change: Fold in the second unit 1 review: JSON numbers are ignored (not read), per-layer TryParse, pinned fallback values, repo-wins and null-path tests, literal key names in tests, whitespace trim, allowlist entries for the new default texts, and the default implementation prompt must ask for the unit heading format PlanDocument parses.
Branch: feature/implementation-mode-review
Worktree: F:\source\McpBridge-wt\implementation-mode

## Units

### Unit 1: Settings keys and defaults
Status: pending

- [ ] Write tests first, using literal key names in the test JSON (plan.implementationPrompt, plan.implementationReviewPrompt, plan.reviewRecheckLimit), and record the red run. Cover: default when unset; global used when repo unset; whitespace repo prompt falls back to global; blank global gives the default; repo and global both set, repo wins (each prompt); each prompt reads its own key (distinct values); keys load without unknown-key problems; SetText round-trips; the two default texts are non-blank, differ from each other and from DefaultReviewPrompt, and the implementation prompt contains the unit heading format PlanDocument parses; a null repo path returns the global value.
- [ ] Limit tests, pinned: global "7" with repo unset gives 7; repo "4" with global "7" gives 4; repo "0", "11", "abc" and blank with global "7" give 7; " 5 " is trimmed to 5; 1 and 10 are accepted; a global "0" or "abc" gives 4; a JSON number (global 6) is ignored and gives 4; a repo JSON number 6 with global "7" gives 7.
- [ ] Add SettingKeys: plan.implementationPrompt and plan.implementationReviewPrompt (text, global with repo override), plan.reviewRecheckLimit (text, global with repo override, read as a string and parsed as an integer 1 to 10, trimmed). Add all three to SettingKeys.ValueKeys; keep them out of the bool Defaults dictionary.
- [ ] Parse the limit per layer with TryParse returning int? (not a single Parse that returns 4): a repo value is used only when it parses, else the global value when it parses, else 4. Put Min=1, Max=10, Default=4 and TryParse in one ConfigHelper class shared by tray and server.
- [ ] Add public constants DefaultImplementationPrompt and DefaultImplementationReviewPrompt in SettingsResolver, with accessors ImplementationPrompt(), ImplementationReviewPrompt() and ReviewRecheckLimit(). Write both default texts out in this unit; the implementation prompt asks for the exact unit heading format PlanDocument parses (read PlanDocument first and quote its format).
- [ ] Add both new default texts to src\MCP\Core\tests\Tools\hardcoded-strings-allowlist.txt, each with a reason comment, as DefaultReviewPrompt has.
- [ ] Until unit 2 lands, list the three keys in GlobalSettingsForm NotOnForm so the Tray key test passes.
- [ ] Gate: ConfigHelper tests, MCP Core tests and Tray tests green. Lite gate green, commit.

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
