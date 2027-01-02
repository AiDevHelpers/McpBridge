---
name: implement-plan
description: Implement an approved plan unit by unit. Use when the user approves a plan, says "implement it", "go ahead", "keep going" or "do the plan", or asks to work through plan units. Uses the plan tool to start, review and mark units, commits each unit, and archives the plan when done.
---

# Implement a plan

Work to the end without stopping for routine steps. Stop only when the user must decide something, or when every unit left is blocked on an answer.

## 1. Start
- Check the plan with `mcp__AiDevHelpers__plan` `action: read`. It must be approved. If it is not, use the `make-plan` skill first.
- Locate the work yourself: the plan's repo and worktree (`git worktree list`), the branch it names (local, then `git fetch` and remote), and the plan's docs. Never ask the user where a unit, branch or repo lives. Report a blocker in one line only when nothing the plan points to has it.
- Concurrency review before any unit starts: the files each unit touches (and whether another unit or worktree changes them), shared state (logs, policy files, plan docs, submodule pointers, build folders), and which units can run in parallel. Record the result in the implement file. A unit that shares a file runs after the other. A shared resource with no safe order is a question for the user: ask with AskUserQuestion before that unit starts.
- Add the section 5 finish steps as the last items of the implement file, so they are tracked like units.
- Create the worktree and branch the repo's rules name (see the git-worktree-workflow skill), then call `action: implement` with `worktree` and `branch`. The tool writes `docs/plans/implement-<name>.md`.

## 2. Review each unit before it starts
- If the plan has no goal context yet, record it first: `action: context`, `stage: goal`. Review refuses without it.
- Call `action: review` for the unit. For a chat-type difficult model the tool returns a handoff prompt: run the review in a read-only Sonnet subagent (standing approval, see `docs/subagent-model-selection.md`), then send its findings back with `action: review` and `findings`.
- Fold the findings into the unit. `set_status` to `in progress` is refused until the unit has a review.
- Between review loop sets, record the flagged areas (`action: context`, `stage: problem`).
- Loop limit: when `recheck` returns `ask: true`, ask the user with AskUserQuestion whether to loop again. On yes, add a problem entry, then `recheck` with `resetLoop: true`. Never reset on your own.
- Findings that reverse a user decision go back to the user as a question.

## 3. Work each unit
- `set_status` to `in progress`. Write the failing test first and record the red run.
- Use Haiku subagents (`model: "haiku"`) for small or isolated files. Check every result yourself: diff, build, tests. Do not mark a unit done on a subagent's word.
- A unit is done only when every test it plans is written and run, and its checks pass. "Done as far as the branch allows" is not done. A gap the unit cannot close becomes a follow-up or a later unit; it never stops the plan.
- When the unit's checks pass, commit it through `git_plan` and `git_confirm`, then `set_status` to `done` with `commit`.
- Merge and push follow the repo and user CLAUDE.md rules. Never push `main` or `dev`.

## 4. Keep going
- Never end the turn while a unit is pending or in progress and not blocked. A commit, merge, green gate, review, subagent report, long turn or status summary is not an end: the next tool call is the next step.
- Any statement that names work still to do is not a stop. That covers a status list, "next I will…", "I'll keep working them", "Unit N is still open…", or a summary of what remains. Treat the statement as the next step and perform it in the same message, with a tool call. Never end a message on one; say what you are doing as the tool call that does it.
- Never ask whether to continue, start the next unit, proceed, move on, keep going or stop, in any wording. The approved plan is the answer.
- Review findings and sub-steps (worktree, branch, review, commit, merge into `wip`, push of the unit's branch) are done, not asked, whatever their number or name. A tool asking for a yes on a sub-step is a tool setting: use the route the plan or rules allow.
- A report of unstarted units or an open gap is not an end. Do not hand the plan back, and do not archive it, while any unit is pending.
- A long turn or a large context is not a reason to stop: the system summarizes older context. Only a failing tool you cannot route around ends the turn early, and then say which step is next.
- For a small choice the plan does not spell out, use common sense: pick the sensible option, note it in the unit, keep going.
- Ask only when the answer could cause a major change: data loss, a push to `main` or `dev`, a release, reversing a user decision, or an unsettled security or cost trade-off. Ask that one question with `set_status` `questions: true` and AskUserQuestion, and keep working the units that do not depend on it.
- The plan proves wrong: `action: revise` with `reason` before going on.

## 5. Finish
These are the last items of the plan, run in this order without asking. Each one starts when the one before it is done:
1. Update every doc the change affects before pushing: the CHANGELOG entry, the feature or change docs (`docs/*.md`, the tool docs such as `mcp-tools.md`, any embedded skill text), and this plan's file (unit status, commit, and its Change line). Nothing the change touches is left stale.
2. Run the lite gate. The full gate only before a PR.
3. Push the branch (`git_plan` push, then `git_confirm`). Never push `main` or `dev`.
4. When every unit is done and pushed, `action: archive`.
5. Report what was done and what was not verified.
