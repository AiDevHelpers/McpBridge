# FileEditHelper plan-then-confirm with IDE routing (.NET scope)
State: implementing
Branch: feat/fileedit-plan-confirm
Worktree: F:\source\McpBridge-wt\fileedit-plan-confirm

## Units

### Unit 1: Resolve submodule state
Status: done

Refresh the index in external/IdeHelpers and check the nested external/ProcessHelpers pointer (dirty, differs from the superproject pin). The user decides which ProcessHelpers copy wins before branching. Stop and ask if unresolved.

### Unit 2: Write failing tests for plan token and hash check
Status: done
Review: model=sonnet prompt=0f3784d367c5
Sonnet review of unit 2 (read-only). 1) Public API: new file_edit actions 'plan' and 'confirm'; confirm takes only the token. Add NotImplementedException stubs so tests compile. 2) Refusal tests need paired success tests and asserted error text. 3) Token binds resolved absolute path, root, operation and content hash; confirm re-supplies nothing; decide whether a refused confirm burns the token. 4) File hash over raw bytes, new-content hash over bytes to be written; add same-length, BOM-only and CRLF/LF tests. 5) Negative and edge tests: failed plan returns no token; plan writes nothing; confirm writes byte-exact backup; concurrent confirms, one wins; token unguessable. 6) Clock and store seams for TTL and persistence; new constructor params optional. 7) All direct-write actions (apply, insert, delete, rename, rollback, batch) are gated; existing callers and tests in CodeWorkTools and FixCodeTools move, and the unit 3 ApplyNow shortcut is revisited. 8) Test roots under F:\scratch, not Path.GetTempPath (C:).
Commit: 71f2d8c4

TDD. In src/Helpers/FileEditHelper/tests: a plan call returns a token bound to path, operation, SHA-256 of the bytes read and SHA-256 of the new content. A confirm with a changed file is refused. A confirm with an unknown or reused token is refused. Tests must fail before unit 3.

### Unit 3: Plan and confirm in FileEditHelper
Status: done
Review: model=sonnet prompt=0f3784d367c5
Unit 3 self-review (calling AI). 1) Conflict: unit 3 keeps an ApplyNow no-token write for CodeWorkTools.cs:197 and FixCodeTools.cs:85, but the user chose to gate all direct writes (unit 2 review item 7). Needs the user's answer before code. 2) Token store is unspecified. Default: a JSON file under the root's .aidevhelpers/plans, one entry per token, with TTL and single-use. 3) The planner has no clock seam, so TTL tests need one (review item 6). 4) Rebuild the planner on FileEditEngine's own validation so plan and apply share one code path (no second write path). 5) Plan must hash the raw bytes and the new bytes (review item 4).
Commit: 0b842213
Questions: yes

Add plan and confirm to FileEditService and FileEditEngine. Tokens have a TTL and are single use, stored outside process memory. Keep the existing dryRun flag for now. Add an ApplyNow entry for internal callers (CodeWorkTools.cs:197, FixCodeTools.cs:85) so they keep the no-token write.

### Unit 4: IIdeEditRouter seam
Status: done
Review: model=sonnet prompt=0f3784d367c5
Unit 4 self-review (calling AI). 1) The seam must be an interface in FileEditHelper with no IDE types, so the helper stays net10.0. 2) The MCP Core implementation must refuse on an ambiguous solution and never fall back to a disk write. 3) The fake-router tests must cover: IDE running with one match, no match, several matches, and router error. 4) IdeInstanceRouter takes a solution path, so the seam must map a workspace root to a solution first; if none or several .sln exist, refuse.
Commit: 89a26c87

Define IIdeEditRouter in FileEditHelper (net10.0, no IDE reference). Implement it in src/MCP/Core (net10.0-windows) over IdeInstanceRouter. Test with a fake router. Refuse on an ambiguous solution; never fall back silently to a disk write.

### Unit 5: Route .NET edits to the IDE
Status: done
Commit: 88d3a2bf

On confirm, .NET files go through the IDE edit path. Refuse when the buffer is dirty. Report the IDE state and chosen solution at plan time. Launch the preferred IDE only at confirm, and refuse VsCode launch until supported. Wait for the IDE with a timeout longer than the 60 s router reply limit.

### Unit 6: Generic text-edit tool for .NET files
Status: done

Add the generic text edit through the IDE for all .NET files. Cover line-ending normalisation, atomic multi-edit per file, and a compile-error check for .cs. Markdown and other non-.NET files are out of scope.

### Unit 7: Replace the existing file_edit IDE shortcut
Status: done

Remove the filter shortcut in McpServiceCollectionExtensions.cs:256-283 that sends file_edit straight to replaceInFile. Route it through the plan and confirm flow, with the approval gate in front.

### Unit 8: Route PatchEngine through the same path or exclude it
Status: done
Commit: a6a3e0f6

PatchEngine has its own write code (CodeWorkHelper/src/Patching/PatchEngine.cs). The user decides whether it joins the new path or stays text-only. Do not change it until decided.

### Unit 9: Update contracts, self-test and tests
Status: done
Commit: 2a770aab (PlanExecutor plan/confirm, contract docs)

Later additions on this unit, merged to wip:
- bd2f170e: PatchEngine routes .NET writes to the IDE through DI (router and applier optional; null means disk, tests only).
- e3eb582a: locked toolset restores the repo root for file_edit when no root argument is given.

Open, not verified live: replaceInFile in a running VS (atomicity, skipped reporting), build and getBuildDiagnostics through the real bridge, locked root on a live locked toolset.

Update file-edit-contract.md, toolset-path-contract.md and SelfTest.md. Run FileEditHelper tests, MCP Core tests and SelfTestCoverageTests. Run the lite gate before the commit.
