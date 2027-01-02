---
name: make-plan
description: Make a plan for a task before any code is written. Use when the user asks to plan, design or write up an approach, or when a task has no approved plan yet. Asks the open questions first, then saves the plan with the plan tool (create, approve, revise).
---

# Make a plan

## 1. Questions first
- Ask every open question with AskUserQuestion, one question per entry, before writing any unit.
- Ask only what changes the plan. For a choice with a clear convention, take the default and name it in the plan.

## 2. Create the plan with the tool
- Call `mcp__AiDevHelpers__plan` with `action: create`, `root` = the repo root, `name` = a lowercase slug such as `2026-12-15-topic`, `title`, and `units` = a JSON array of `{title, body}`.
- Each unit gives the failing test to write first, the files it touches, and a done-state that can be checked.
- Do not write `docs/plans/*.md` by hand. Do not use plan mode unless the user asks for it.

## 2a. Master plan for a set of plans
- When the work is several plans, make one master plan. Each child plan is one master unit, in the order the plans must run, with the units it depends on named.
- Coverage: before review, list every open item of each child plan (unchecked boxes and units not done). Each item maps to a master unit, or is marked out of scope with a reason the user agrees to. Nothing is dropped silently.
- Order: a unit that shares a file with another runs after it. A unit that needs another's result names it. Units that are independent are marked as able to run in parallel.
- Record the coverage list and the order in the master plan's context (`action: context`: `stage: goal` for the goal, `stage: problem` for the gaps), so the review carries them.
- Treat a missing item, or an order that breaks a dependency or a shared file, as a finding in review.
- Dependencies: the master lists each child's `Depends on` plans, and the child's header names the same plans. A dependency the master does not list is a finding.

## 2b. Child plans
- A child plan names its master in its header: `Master: <master plan name>`. When the plan loads, the master must exist and list this child. A mismatch stops the load and is reported, never guessed.
- A child plan with a dependency names it in its header: `Depends on: <plan names>`.

## 3. Review before asking
- The user can bypass any review, in any plan, by saying so in chat; then skip it and record that the user skipped it. A change to a plan whose finding the user already answered needs no full review unless the change is substantial. Skip this whole section for a minor change: one unit, a few lines in one place, no new decision and no shared resource. Make the plan and ask for approval without review, Sonnet subagents and plan-level review.
- Record the goal first: `action: context`, `stage: goal`, `context` = the plan's goal in one or two sentences. Review refuses until a goal exists, and the goal is sent with every review request.
- Before asking the user to approve, review every unit, each in its own read-only Sonnet subagent: call `mcp__AiDevHelpers__plan` `action: review` per unit (`unit` = its number), give any handoff prompt it returns to the subagent, and send the findings back. Units review in parallel where they share no file. Each subagent ends with `Concurrency: likely-ok` or `Concurrency: no` and lists the files and shared resources its unit touches.
- Then run the plan-level concurrency review: `action: review` with `unit: 0`, in a read-only Sonnet subagent, given every unit's findings and its `Concurrency` line. Record the result in the plan, and show it with the approval question.
- For a multi-plan orchestrator, run the same plan-level review once across all child plans' units, after each child has its own.
- A review is not a stop. While review subagents run, keep reviewing the units that do not wait on them. Record each finding set as it comes back and continue. Never end the turn or ask the user to continue because a review is pending.
- The subagent is read-only and returns findings only; it never edits the plan or calls the plan tool. If the subagent is refused or cannot start (auto mode can deny it), do not retry it or run the review another way. Ask the user how to proceed. The main thread records the findings with `action: review`, `unit`, and `findings`.
- Fold every finding into the plan automatically, with no question to the user (`revise` for units not done). Only a finding that changes a decision the user already made goes to the user, as a question. Do this in the same turn, as soon as a review completes and again as soon as the user answers a question; never ask whether to fold it in.
- Each new loop set: record the flagged areas first (`action: context`, `stage: problem`, `context` = the areas), so the next review carries them.
- Open questions from a review: have the reviewer mark each `QUESTION:` line `[major change]` or `[minor change]`, and mark any it left unmarked yourself. Major means the answer could change the plan's design, scope, data, security or a user decision. Show the mark with the question. Fold the answers in, then: if any answered question was a major change, ask with AskUserQuestion "Review again or continue?"; if there was no major change, fold them in and continue: no question and no new review.
- At the loop limit, `recheck` returns `ask: true`. Ask the user with AskUserQuestion whether to loop again. On yes, add a problem entry, then `recheck` with `resetLoop: true`. Never reset without a yes.
- Only then ask the user to approve. Never ask for approval before every unit has a review.

## 4. Approve
- Use `action: approve` only after the user approves the plan. Never approve your own plan.

## 5. Change it
- A unit proves wrong or incomplete: `action: revise` with `reason`. Done units are kept.
- The user reverses a decision: revise, then list the units that changed in your reply.

## 6. Hand off
- Once approved, implement it with the `implement-plan` skill and name the plan.
