# Implement: Implementation-mode conversion and re-review loop
Plan: docs/plans/2026-12-27-implementation-mode-review.md
Worktree: F:\source\McpBridge-wt\implementation-mode
Branch: feature/implementation-mode-review

Use the AiDevHelpers MCP tools for every step they cover, in the preferred IDE (ide_get_preferred; when none is stored, the IDE that has the solution open, else Visual Studio).

Build a changed project as soon as no other step or running unit will change it, or a project it uses, before its next test. Build only the changed projects and the test projects they affect, once, then test without building again. Clean and rebuild the solution only when an error blocks the work and a normal build cannot clear it.

## Unit 1: Settings keys and defaults

- [ ] Add SettingKeys for plan.implementationPrompt (text, global with repo override), plan.implementationReviewPrompt (text, global with repo override) and plan.reviewRecheckLimit (int, 1 to 10, default 4).
- [ ] Add default texts for both prompts in SettingsResolver, following the review.prompt pattern.
- [ ] Write tests first: default when unset, repo override wins, blank repo value ignored, limit outside 1 to 10 falls back to 4.
- [ ] Lite gate green, commit.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 2: Tray Config page controls

- [ ] Add two multi-line text boxes for the implementation and implementation-review prompts, showing the default when unset and saving nothing when unchanged.
- [ ] Add a dropdown of 1 to 10 for the re-review limit, default 4, saved only when changed.
- [ ] Write form tests first: load shows defaults, unchanged save writes nothing, dropdown saves the chosen value.
- [ ] Lite gate green, commit.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 3: Convert approved plan to implementation plan

- [ ] After plan approve, send the approved plan with plan.implementationPrompt to the difficult model and save the reply as the implementation plan steps.
- [ ] Keep the existing implement action as the writer of docs/plans/implement-<name>.md; the conversion output feeds it.
- [ ] Write tests first with a fake difficult model: conversion request carries the prompt, reply is saved, refusal leaves the plan unchanged.
- [ ] Lite gate green, commit.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 4: Planner step: unit count and run range

- [ ] When the implementation plan is approved, count its units from the saved steps file.
- [ ] Report the run as "do units 1 to N", where N is that count, and start only when the person says so.
- [ ] Write tests first: a plan with N units reports 1 to N, a plan with no units is refused, the count is read from the file and not from the chat.
- [ ] Lite gate green, commit.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 5: Review loop with re-review limit

- [ ] Run the review of the plan (stage 1) and of the implementation plan (stage 2) with plan.implementationReviewPrompt for stage 2.
- [ ] For each finding, fold it into the plan. For each question, answer it yourself when it is easy; stop and ask the person in chat when it is hard, then fold in the answer.
- [ ] After changes, automatically re-review only the changed sections, up to plan.reviewRecheckLimit passes per stage.
- [ ] When the limit is reached, ask the person in chat whether to continue looping; do not continue without a yes.
- [ ] Write tests first: re-review touches only changed units, stops at the limit, asks after the limit, hard questions stop the loop.
- [ ] Lite gate green, commit.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 6: Docs and full gate

- [ ] Update docs/features.md with the two prompts, the re-review limit, the planner step and the loop behaviour.
- [ ] Run the full gate before any PR to dev or main.
- [ ] Merge the finished branch into local wip without a PR; do not push wip.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.
