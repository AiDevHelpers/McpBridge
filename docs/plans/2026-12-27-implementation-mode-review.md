# Implementation-mode conversion and re-review loop
State: implementing
Change: Add a planner step after the implementation plan is approved: count its units and state the run as "do units first to last".
Branch: feature/implementation-mode-review
Worktree: F:\source\McpBridge-wt\implementation-mode
Concurrency: 3bf5192d7f01

## Units

### Unit 1: Settings keys and defaults
Status: pending
Depends: none

- [ ] Add SettingKeys for plan.implementationPrompt (text, global with repo override), plan.implementationReviewPrompt (text, global with repo override) and plan.reviewRecheckLimit (int, 1 to 10, default 4).
- [ ] Add default texts for both prompts in SettingsResolver, following the review.prompt pattern.
- [ ] Write tests first: default when unset, repo override wins, blank repo value ignored, limit outside 1 to 10 falls back to 4.
- [ ] Lite gate green, commit.

### Unit 2: Tray Config page controls
Status: pending
Depends: 1

- [ ] Add two multi-line text boxes for the implementation and implementation-review prompts, showing the default when unset and saving nothing when unchanged.
- [ ] Add a dropdown of 1 to 10 for the re-review limit, default 4, saved only when changed.
- [ ] Write form tests first: load shows defaults, unchanged save writes nothing, dropdown saves the chosen value.
- [ ] Lite gate green, commit.

### Unit 3: Convert approved plan to implementation plan
Status: pending
Depends: 1

- [ ] After plan approve, send the approved plan with plan.implementationPrompt to the difficult model and save the reply as the implementation plan steps.
- [ ] Keep the existing implement action as the writer of docs/plans/implement-<name>.md; the conversion output feeds it.
- [ ] Write tests first with a fake difficult model: conversion request carries the prompt, reply is saved, refusal leaves the plan unchanged.
- [ ] Lite gate green, commit.

### Unit 4: Planner step: unit count and run range
Status: pending
Depends: 3

- [ ] When the implementation plan is approved, count its units from the saved steps file.
- [ ] Report the run as "do units 1 to N", where N is that count, and start only when the person says so.
- [ ] Write tests first: a plan with N units reports 1 to N, a plan with no units is refused, the count is read from the file and not from the chat.
- [ ] Lite gate green, commit.

### Unit 5: Review loop with re-review limit
Status: pending
Depends: 1, 3

- [ ] Run the review of the plan (stage 1) and of the implementation plan (stage 2) with plan.implementationReviewPrompt for stage 2.
- [ ] For each finding, fold it into the plan. For each question, answer it yourself when it is easy; stop and ask the person in chat when it is hard, then fold in the answer.
- [ ] After changes, automatically re-review only the changed sections, up to plan.reviewRecheckLimit passes per stage.
- [ ] When the limit is reached, ask the person in chat whether to continue looping; do not continue without a yes.
- [ ] Write tests first: re-review touches only changed units, stops at the limit, asks after the limit, hard questions stop the loop.
- [ ] Lite gate green, commit.

### Unit 6: Docs and full gate
Status: pending
Depends: 1, 2, 3, 4, 5

- [ ] Update docs/features.md with the two prompts, the re-review limit, the planner step and the loop behaviour.
- [ ] Run the full gate before any PR to dev or main.
- [ ] Merge the finished branch into local wip without a PR; do not push wip.
