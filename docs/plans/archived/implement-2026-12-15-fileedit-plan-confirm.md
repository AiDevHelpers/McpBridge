# Implement: FileEditHelper plan-then-confirm with IDE routing (.NET scope)
Plan: docs/plans/2026-12-15-fileedit-plan-confirm.md
Worktree: F:\source\McpBridge-wt\fileedit-plan-confirm
Branch: feat/fileedit-plan-confirm

## Unit 1: Resolve submodule state

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Refresh the index in external/IdeHelpers and check the nested external/ProcessHelpers pointer (dirty, differs from the superproject pin). The user decides which ProcessHelpers copy wins before branching. Stop and ask if unresolved.

## Unit 2: Write failing tests for plan token and hash check

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

TDD. In src/Helpers/FileEditHelper/tests: a plan call returns a token bound to path, operation, SHA-256 of the bytes read and SHA-256 of the new content. A confirm with a changed file is refused. A confirm with an unknown or reused token is refused. Tests must fail before unit 3.

## Unit 3: Plan and confirm in FileEditHelper

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Add plan and confirm to FileEditService and FileEditEngine. Tokens have a TTL and are single use, stored outside process memory. Keep the existing dryRun flag for now. Add an ApplyNow entry for internal callers (CodeWorkTools.cs:197, FixCodeTools.cs:85) so they keep the no-token write.

## Unit 4: IIdeEditRouter seam

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Define IIdeEditRouter in FileEditHelper (net10.0, no IDE reference). Implement it in src/MCP/Core (net10.0-windows) over IdeInstanceRouter. Test with a fake router. Refuse on an ambiguous solution; never fall back silently to a disk write.

## Unit 5: Route .NET edits to the IDE

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

On confirm, .NET files go through the IDE edit path. Refuse when the buffer is dirty. Report the IDE state and chosen solution at plan time. Launch the preferred IDE only at confirm, and refuse VsCode launch until supported. Wait for the IDE with a timeout longer than the 60 s router reply limit.

## Unit 6: Generic text-edit tool for .NET files

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Add the generic text edit through the IDE for all .NET files. Cover line-ending normalisation, atomic multi-edit per file, and a compile-error check for .cs. Markdown and other non-.NET files are out of scope.

## Unit 7: Replace the existing file_edit IDE shortcut

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Remove the filter shortcut in McpServiceCollectionExtensions.cs:256-283 that sends file_edit straight to replaceInFile. Route it through the plan and confirm flow, with the approval gate in front.

## Unit 8: Route PatchEngine through the same path or exclude it

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

PatchEngine has its own write code (CodeWorkHelper/src/Patching/PatchEngine.cs). The user decides whether it joins the new path or stays text-only. Do not change it until decided.

## Unit 9: Update contracts, self-test and tests

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Verify: run the lite gate for the touched projects.
- [ ] Commit the unit on the worktree branch.

Update file-edit-contract.md, toolset-path-contract.md and SelfTest.md. Run FileEditHelper tests, MCP Core tests and SelfTestCoverageTests. Run the lite gate before the commit.
