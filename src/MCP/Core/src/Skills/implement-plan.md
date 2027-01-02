---
name: implement-plan
description: Implement an approved plan unit by unit. Use when the user approves a plan, says "implement it", "go ahead", "keep going" or "do the plan", or asks to work through plan units. Uses the plan tool to start, review and mark units, commits each unit, and archives the plan when done.
---

# Implement a plan

Work to the end without stopping for routine steps. Stop only when the user must decide something, or when every unit left is blocked on an answer.

## 1. Start
- Check the plan with `mcp__AiDevHelpers__plan` `action: read`. It must be approved. If it is not, use the `make-plan` skill first.
- Locate the work yourself before anything else: the plan's repo and worktree (`git worktree list`), the branch it names (local, then `git fetch` and remote), and the plan's own docs. Never ask the user where a unit, branch or repo lives. Keep searching until it is found; only when it truly is not anywhere the plan points, report that in one line as a blocker.
- Concurrency review before any unit starts. For the whole plan, check:
  - the files each unit touches, and whether another unit or another chat's worktree (`git worktree list`, open branches) changes the same files;
  - shared state the units write: logs, policy files, the plan's own docs, submodule pointers, build output folders;
  - which units can run in parallel without sharing a file, and which need an exclusive resource (one IDE instance, one build folder, one test database).
  Record the result in the implement file before the first unit. A unit that shares a file with another runs after it, not beside it. A shared resource with no safe order is a question for the user: ask it with AskUserQuestion before the unit starts.
- Add the section 5 finish steps (docs, lite gate, push, archive, report) as the last items of the implement file, so they are tracked like units.
- Create the worktree and branch the repo's rules name (see the git-worktree-workflow skill), then call `action: implement` with `worktree` and `branch`. The tool writes `docs/plans/implement-<name>.md`.

## 2. Review each unit before it starts
- If the plan has no goal context yet, record it first: `action: context`, `stage: goal`. Review refuses without it, and the goal is sent with each review request.
- Call `action: review` for the unit. For a chat-type difficult model the tool returns a handoff prompt: run the review in a read-only Sonnet subagent (standing approval, see `docs/subagent-model-selection.md`), then send its findings back with `action: review` and `findings`.
- Fold the findings into the unit. `set_status` to `in progress` is refused until the unit has a review.
- Between review loop sets, record the flagged areas (`action: context`, `stage: problem`) so the next review carries them.
- Loop limit: when `recheck` returns `ask: true`, ask the user with AskUserQuestion whether to loop again. On yes, add a problem entry, then `recheck` with `resetLoop: true`. Never reset on your own.
- Findings that reverse a user decision go back to the user as a question.

## 3. Work each unit
- `set_status` to `in progress`. Write the failing test first and record the red run.
- Use Haiku subagents (`model: "haiku"`) for small or isolated files. Check every result yourself: diff, build, tests. Do not mark a unit done on a subagent's word.
- A unit is done only when every test it plans is written and run, and its checks pass. "Done as far as the branch allows" is not done. A gap the unit cannot close (for example a host that does not exist yet) becomes a follow-up in the plan or a later unit, and the unit is then finished or the gap is assigned; it never stops the plan.
- When the unit's checks pass, commit it through `git_plan` and `git_confirm`, then `set_status` to `done` with `commit`.
- Merge and push follow the repo and user CLAUDE.md rules. Never push `main` or `dev`.

## 4. Keep going
- Start the next unit at once. Do not wait between units and do not end the turn on a status summary.
- The turn ends only when every unit is done, or every unit left is blocked on a user answer. A commit, a merge, a green gate, a finished review, a subagent report, a long unit, a partly done unit or a step to hand off is not an end. After each, the next tool call is the next step of the plan.
- Never call `wrap_up` with a recap, and never write a closing message, while a unit is pending or in progress and not blocked. Progress notes go in one line beside the next tool call.
- A message with no tool call ends the turn. While a unit is open, never send one, whatever it says: a status list of remaining units, "I'll keep working them in that order", "Unit N is still open. Still to do, in order: …", or "next I will…" are all stops. A list of open units or remaining steps is not a report to end on: it is the next tool call's work, so make that call. Say what you are doing in the same message as the tool call that does it, then make that call.
- Never ask whether to continue, whether to start the next unit, whether to proceed with the plan, or whether to stop. The approved plan is the answer to all of these. This covers every form of it, including "Continue unit 2 with smells 23 next?", "Shall I move on?" and "Want me to keep going?". Never put a "continue", "next" or "proceed" question to the user in any wording.
- Review findings are not questions. A smell, SOLID, single-responsibility or performance check that finds something: fix it in the unit, or if it is out of the unit's scope, record it as a follow-up in the plan. Never ask whether to fix, defer or take the next finding, whatever its number or name.
- The same goes for sub-steps the unit already implies (worktree, branch, review, commit, merge into `wip`, push of the unit's branch): do them, do not ask. A tool that asks for a yes on one of them is a tool setting, not a user decision: use the route the plan or rules already allow (for example a branch in this chat's own worktree) and keep going.
- A report that some units are not started, or that a gap is open, does not end the turn. Work the next unit. Do not hand the plan back, and do not archive it, while any unit is still pending.
- A unit too big for one turn is split into steps in the implement file, and the work continues at the next step in the same turn. A long turn is not a reason to stop. Never end the turn, hand the plan back, or write a closing message because the turn has run long or the context is large: the system summarizes older context automatically, so keep working. Only a failing tool you cannot route around ends the turn early, and then say which step is next.
- Use common sense. For a small choice the plan does not spell out, pick the sensible option, note it in the unit, and keep going.
- Ask only when the answer could cause a major change: data loss, a push to `main` or `dev`, a release, reversing a user decision, or a security or cost trade-off the plan does not settle. Ask that one question, then keep working the units that do not depend on the answer.
- A question that meets that bar arises mid-plan: `set_status` with `questions: true`, ask with AskUserQuestion.
- The plan proves wrong: `action: revise` with `reason` before going on.

## 5. Finish
These are the last items of the plan, run in this order without asking. Each one starts when the one before it is done:
1. Update every doc the change affects before pushing: the CHANGELOG entry, the feature or change docs (`docs/*.md`, the tool docs such as `mcp-tools.md`, any embedded skill text), and this plan's file (unit status, commit, and its Change line). Nothing the change touches is left stale.
2. Run the lite gate. The full gate only before a PR.
3. Push the branch (`git_plan` push, then `git_confirm`). Never push `main` or `dev`.
4. When every unit is done and pushed, `action: archive`.
5. Report what was done and what was not verified.
