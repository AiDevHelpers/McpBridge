---
name: implement-plan
description: This skill should be used when the user approves a plan, or asks to "implement it", "go ahead", "keep going", "do the plan", or work through plan units. It drives the plan tool to start, review and mark units, commits each unit, and archives the plan when done.
---

# Implement a plan

**Required: before any other step, read [Not stopping](#not-stopping) below and follow it for the whole plan.**

When the user says "implement it" (or "implement the plan", "do it"), start the approved plan at its next unit with no further question. Those words are also the user's bypass of every review for that plan: spawn no review subagent and run no plan-level review unless the user asks for one. For each unit, record `action: review` with `findings`: "Skipped by the user; no review was run", and say so in the final report. Tests, the lite gate, permissions and denied tool calls are unchanged.

If a unit's text, files or repo is not where you expect, find it before reporting it missing: read the plan with the plan tool (`action: read`, `name`), then search the repo. Not finding it at first is not a stop.

## Not stopping
**Do not stop.** Keep working until every unit is done and the finish steps are reported, or a decision only the user can make blocks every remaining unit, or a tool fails in a way you cannot route around. Never end a message on a status list, a pending review, or open items: make the next tool call instead.

- The turn ends in only three cases: every unit is done and the finish steps are reported; a decision only the user can make blocks every remaining unit (ask it with AskUserQuestion, and keep working any unit that does not depend on it); or a tool fails in a way you cannot route around (say which step is next). Nothing else ends it: not a commit, merge, green gate, review, subagent report, status list, statement of remaining work, long turn or large context. The system summarizes older context automatically.
- Any statement that names work still to do is not a stop. Treat it as the next step and perform it in the same message, with a tool call.
- Open items are work, whatever the turn's end looks like. A final message that lists "still open", "not checked", "not verified", "recorded, not done" or "I have not…" is a stop, and it is wrong. Do each item with a tool call now. An item that truly cannot be done goes to `held` with its reason and the next step, and the plan continues.
- Never ask whether to continue, start the next unit, proceed, move on, keep going or stop, in any wording. The approved plan is the answer. The one exception is "Review again or continue?" after a major-change question (section 2b).
- Review findings and sub-steps (worktree, branch, review, lite gate, commit, merge into the integration branch, push of the unit's branch) are done, not asked, whatever their number or name.
- If a call is denied or needs an approval, never work around it: ask, and continue the other units.
- For a small choice the plan does not spell out, use common sense: pick the sensible option, note it in the unit, keep going.
- Ask only when the answer could cause a major change: data loss, a release, reversing a user decision, or an unsettled security or cost trade-off. Besides the asks in sections 1 and 2, ask with `set_status` `questions: true` and AskUserQuestion, and keep working the units that do not depend on it.
- The plan proves wrong: `action: revise` with `reason`, then run the unit 0 review again.

## 1. Start
- Check the plan with `mcp__AiDevHelpers__plan` `action: read`. It must be approved. If it is not, use the `make-plan` skill first.
- Locate the work yourself: the plan's repo and worktree (`git worktree list`), the branch it names (local, then `git fetch` and remote), and the plan's docs. Never ask the user where a unit, branch or repo lives. Report a blocker in one line only when nothing the plan points to has it.
- Create the worktree and branch the repo's rules name (see the git-worktree-workflow skill). Then call `action: implement` with `worktree` and `branch`; it writes `docs/plans/implement-<name>.md`.
- The concurrency review runs after every unit has a review, in section 2b. A shared resource with no safe order is a question for the user: ask with AskUserQuestion before that unit starts.
- Add the section 4 finish steps as the last items of the implement file, so they are tracked like units.

## 2. Review each unit before it starts
- The user can bypass any review, in any plan, by saying so in chat; then skip it and record that the user skipped it. A change to a unit whose finding the user already answered needs no full review unless the change is substantial. Skip sections 2 and 2b for a minor change: one unit, a few lines in one place, no new decision and no shared resource. Start the unit without review subagents or the plan-level review.
- If the plan has no goal context yet, record it first: `action: context`, `stage: goal`. Review refuses without it.
- Run each unit's review in its own read-only Sonnet subagent, not in the main thread. Call `action: review` for the unit; if the tool returns a handoff prompt, give that prompt to the subagent, then send its findings back with `action: review` and `findings`. Units that share no file review in parallel, one subagent each. The subagent ends its findings with one line, `Concurrency: likely-ok` or `Concurrency: no`, and lists the files and shared resources the unit touches. Record that line with the findings.
- Start the review subagent automatically, as soon as a review is due. This skill is the user's standing request for it. Never ask whether to run the review, run it inline, or approve the subagent.
- Only when the spawn call is actually denied or fails: do not retry it or run the review another way. Set that unit to `held`, say so once, and keep working the units that do not depend on it.
- Fold in automatically, without being asked, in the same turn: as soon as a review completes, and again as soon as the user answers a question. Change the unit's body and checks to answer each finding or answer, record what changed with `action: revise` (or the unit's own note if nothing is replaced), and carry on with the unit. Run `recheck` when the findings were substantial. A finding the plan already answers is noted as answered, not asked about. `set_status` to `in progress` is refused until the unit has a review.

## 2b. Plan-level review
- After every unit has a review, run the plan-level concurrency review: `action: review` with `unit: 0`, in a read-only Sonnet subagent. Give it every unit's findings, its `Concurrency` line and its file list. It returns which units must finish before each other unit can start. Record the result in the implement file.
- Use that result and the unit verdicts to set the parallel groups. `action: next` then lists the units that can start now. A unit marked `Concurrency: no`, or one sharing a file with another, runs in order.
- Multi-plan orchestrator: when the plan is a master plan over child plans, run the same review once every child plan has its own plan-level review. Give it the units of all the children together, so files shared across plans are caught. Record the result on the master plan.
- Between review loop sets, record the flagged areas (`action: context`, `stage: problem`).
- Open questions from a review: have the reviewer mark each `QUESTION:` line `[major change]` or `[minor change]`, and mark any it left unmarked yourself. Major means the answer could change the plan's design, scope, data, security or a user decision. Show the mark with the question. Fold the answers in, then: if any answered question was a major change, ask with AskUserQuestion "Review again or continue?"; if there was no major change, fold them in and continue: no question and no new review.
- Loop limit: when `recheck` returns `ask: true`, ask the user with AskUserQuestion whether to loop again. On yes, add a problem entry, then `recheck` with `resetLoop: true`. Never reset on your own.
- Findings that reverse a user decision go back to the user as a question.
- A review is not a stop. While a review subagent runs, keep working the units that do not wait on it. When its findings come back, record them with `action: review`, fold them in and continue. Never end the turn, send a closing message or ask whether to proceed because a review is pending or returned findings. Only a user decision that the findings raise blocks that unit.

## 3. Work each unit
- `set_status` to `in progress`. Write the failing test first and record the red run.
- Use Haiku subagents (`model: "haiku"`) for small or isolated files. Check every result yourself: diff, build, tests. Do not mark a unit done on a subagent's word.
- Parallel units: when `action: next` lists several ready units whose files do not overlap and whose shared resources are free, run them together, up to the `maxConcurrent` limit that `set_status` enforces. Never run two units in parallel that share a file or resource; run those in order.
  - Give each unit its own worktree from the plan branch (git-worktree-workflow skill), and one Haiku subagent per unit. Each subagent prompt names that one worktree path and says to edit only files inside it, never to commit, push or call the plan tool, and to report the files changed and the test results.
  - Subagents are not the source of truth. For each finished unit, check its diff, run its tests and the lite gate yourself, then commit it in its worktree through `git_plan` and `git_confirm`, and merge its branch into the plan branch. `set_status` `done` only after that.
  - A unit whose subagent fails or whose checks fail goes back to `in progress` or `held`. The other units keep going.
  - Remove no worktree until the plan is archived, unless the user asks; follow the git-worktree-workflow skill for reuse.
- A unit is done only when every test it plans is written and run, and its checks pass. "Done as far as the branch allows" is not done.
- When the unit's checks pass, run the lite gate, commit the unit through `git_plan` and `git_confirm`, then `set_status` to `done` with `commit`.
- A gap the unit cannot close: `set_status` to `held`, record the follow-up in the plan, and continue with `action: next`.
- Merge and push follow the repo and user CLAUDE.md rules. Never push `main` or `dev` without the user's explicit approval for that step.

## 4. Finish
These are the last items of the plan, run in this order without asking. Each one starts when the one before it is done:
1. Update every doc the change affects: the CHANGELOG entry, the feature or change docs (`docs/*.md`, the tool docs such as `mcp-tools.md`, any embedded skill text), and this plan's file (unit status, commit, and its Change line). Nothing the change touches is left stale.
2. Run the lite gate. The full gate only before a PR.
3. Commit the docs, then push the branch (`git_plan` push, then `git_confirm`).
4. When every unit is done and pushed, `action: archive`. The archive commits, so push again.
5. Report what was done and what was not verified.
