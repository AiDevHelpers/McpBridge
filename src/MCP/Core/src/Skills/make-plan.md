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

## 3. Review before asking
- Record the goal first: `action: context`, `stage: goal`, `context` = the plan's goal in one or two sentences. Review refuses until a goal exists, and the goal is sent with every review request.
- Before asking the user to approve, review every unit: `mcp__AiDevHelpers__plan` `action: review` per unit (`unit` = its number).
- For a handoff (calling-ai, sonnet) result, run the review in a read-only Sonnet subagent (standing approval, see `docs/subagent-model-selection.md`) with the prompt the tool returns, then send its findings back with `action: review`, `unit`, and `findings`.
- Fold the findings into the plan (`revise` for units not done). Findings that change a user decision go to the user as questions.
- Each new loop set: record the flagged areas first (`action: context`, `stage: problem`, `context` = the areas), so the next review carries them.
- At the loop limit, `recheck` returns `ask: true`. Ask the user with AskUserQuestion whether to loop again. On yes, add a problem entry, then `recheck` with `resetLoop: true`. Never reset without a yes.
- Only then ask the user to approve. Never ask for approval before every unit has a review.

## 4. Approve
- Use `action: approve` only after the user approves the plan. Never approve your own plan.

## 5. Change it
- A unit proves wrong or incomplete: `action: revise` with `reason`. Done units are kept.
- The user reverses a decision: revise, then list the units that changed in your reply.

## 6. Hand off
- Once approved, implement it with the `implement-plan` skill and name the plan.
