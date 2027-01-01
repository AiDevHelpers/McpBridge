# Implement: File-type router, file_read, and newline matching
Plan: docs/plans/2027-01-01-file-router-and-read.md
Worktree: F:\source\McpBridge-wt\file-router-and-read
Branch: feat/file-router-and-read

Use the AiDevHelpers MCP tools for every step they cover, in the preferred IDE (ide_get_preferred; when none is stored, the IDE that has the solution open, else Visual Studio).

Build a changed project as soon as no other step or running unit will change it, or a project it uses, before its next test. Build only the changed projects and the test projects they affect, once, then test without building again. Clean and rebuild the solution only when an error blocks the work and a normal build cannot clear it.

## Unit 1: File-type router with registered providers

- [ ] Define IFileTypeHelper in FileEditHelper: Extensions; CanHandle(action, parameters) -> bool; Execute(FileEditRequest request, string root, bool dryRun, CancellationToken ct) -> EditResult. A provider claims only the actions it runs; anything else falls back to the current path. Read routing and the text reader are built in unit 2.
- [ ] One dispatch point per request type: FileEditService.ExecuteAsync for FileEditRequest; FileEditPlanner.ApplyAsync for EditOperation. ExecuteAsync must not dispatch a request that then reaches ApplyAsync a second time. A test asserts each helper runs exactly once.
- [ ] The router checks root and resolves the path before calling any helper. A claiming helper is never called for a path outside root, including through a junction. Backup and dry run stay owned by the existing engine (the helper returns a plan or an EditResult; it does not write backups itself).
- [ ] Register the router and the helpers in DI. Tests resolve FileEditService and PatchEngine from DI and assert both see the same helpers (a hand-built router passes even when DI is wrong).
- [ ] Providers are skipped when FileEditPlanner.RequiresIde is true (the .NET file types: .cs, .fs, .vb, .csproj, .fsproj, .vbproj, .props, .targets, .slnx, .sln, .xaml, .resx). The fake's call count is 0 for those.
- [ ] PatchEngine (the model-server interceptor path): route it through the router (decided). Its two entry points are PlanAndConfirmAsync (PatchEngine.cs:51, via PlanExecutor.cs:87) and ApplyAsync (PatchEngine.cs:56, via SimpleModelServerInterceptorService.cs:268). Keep today's behaviour that matters: re-index after apply, CodeWorkOptions.BackupPath with its rollback, and the rename flags. ToFileEdit (PatchEngine.Plan.cs:37) keeps WholeWordOnly and ReplaceInComments instead of dropping them.
- [ ] Create is FileEditPlanner.CreateAsync. Rollback dispatches on targetFilePath; create on filePath. State both.
- [ ] Unknown actions (method, section) reach the router; the legacy UnknownAction default stays for actions no provider claims.
- [ ] Tests with fake registered helpers: a claiming helper is called once and the legacy path is not; CanHandle false falls back; a .cs file with a provider gets IDE routing and the fake's count is 0; the rollback claimed by targetFilePath extension while filePath has another; create claimed by a helper; PlanAndConfirmAsync through PlanExecutor reaches a fake helper; ApplyAsync through the interceptor; PatchEngine re-index; custom backup folder plus rollback; rename flags kept; every legacy action on .md (apply, delete, rename, create, rollback) behaves as today; a path outside root never reaches a helper, including through a junction; duplicate registration throws; case-insensitive pick; no extension; multi-dot name; fix_code and code_work confirm reach the router; reply fields asserted exactly: ok, filePath, linesChanged, backupPath, dryRun, description, error.
- [ ] Lite gate green. Commit, push, merge into wip.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 2: file_read over HTTP with a prompt for outside roots

- [ ] The server is already HTTP only; no stdio transport remains. The no-approval-channel branch covers hosts or tests that have no channel.
- [ ] Read routing: file_read goes through the router. Build the text reader here, and the read provider contract. Test that a read fallback picks the text reader.
- [ ] Root: an omitted root gets the locked repo root (add file_read to FileEditLockedRoot.RootToInject). With no root and no locked repo, refuse (decided). A passed root is not overwritten.
- [ ] Trust: a lock taken from an explicit root argument is not trusted. ToolsetRepoDiscovery.LockFor re-locks the session to the passed root before the gate runs (ToolsetRepoDiscovery.cs:49-63, ToolsetSessionLock.cs:32-43), so only a lock taken without an explicit root counts. Test: locked to A, a call with root B prompts, and a second call with root B still prompts after a denial.
- [ ] Gate: name file_read and file_edit explicitly in the live filter (McpServiceCollectionExtensions.cs:317) and in ApprovalScope.GateAsks. Do not widen by level; file_edit is [SafeTool] (level None). Other Low tools keep their behaviour: test script_run and another Low tool do not newly prompt.
- [ ] Path rules per case: an absolute or .. path outside root prompts when root is outside the locked repo and approval roots; a link inside root that points outside is refused without a prompt; a relative filePath is joined with root for both the gate and NeedsClaudeFolders (one root-aware path list, so an additionalDirectories root asks once); WorkspacePathGuard refuses what remains outside.
- [ ] Prompt target: put the resolved full path in Target for file_read and file_edit, so the person sees what they approve. Assert it in the prompt test.
- [ ] ApprovalScope.PathKeys gains targetFilePath and backupPath for file_edit; a rollback's outside targetFilePath is tested.
- [ ] Trusted additionalDirectories ask once: stated in the docs.
- [ ] CallToolStages.cs holds an unwired copy of root injection and the approval gate (only tests reference it). Tests run through the host's CallTool pipeline. Update or delete the copy.
- [ ] Locked repo root goes into ourRoots, so a locked, unindexed repo does not prompt on its own files.
- [ ] Reply: path (full), encoding, bytes, sha256 of the whole file (Sha256Hex.OfBytes of the raw bytes, BOM included), lineEndings (LF, CRLF, mixed, none), lineCount (a trailing newline adds no line; empty is 0), range {startLine, endLine}, lines [{n, text}]. sha256 and lineCount describe the whole file when a range is given.
- [ ] Reply size follows each client's limits through AgentFormatting (decided): no fixed cap. Test a large file's ranged read through the pipeline for a small-budget client and a large one, and that each reply is valid JSON.
- [ ] Encoding: extract the BOM helper from FileEditEngine.DetectEncoding (private, not strict today). Add UTF-32 detection, and state whether file_edit writes or refuses UTF-32 (it must keep the preamble if it writes). Strict decoders on every read path. A NUL check refuses ASCII-only BOM-less UTF-16, which is valid UTF-8 with NULs.
- [ ] Bridges: the VS engine (external/IdeHelpers, .NET Framework) and the VS Code bridge (TypeScript) cannot share the C# helper. Each mirrors the rules, with bridge tests here. The submodule steps (branch, push, merge, pointer) are in this unit.
- [ ] Tests through the real pipeline: registration; file_read in BuiltInAllow; outside-root prompt with the path in Target; denial reads nothing; a file_edit outside-root denial writes nothing (rollback and create included); a symlinked file and a junction pointing outside are refused or prompted as decided; a relative path through a junction; an omitted root; a passed root not overwritten; no root and no locked repo refused; the locked-to-A, root-B case; an absolute and a .. path; startLine 0, past EOF, endLine before startLine, endLine past EOF, single bound, missing file, directory; UTF-8 BOM; UTF-16 LE and BE; UTF-32; Latin-1 and BOM-less UTF-16 (ASCII-only included) refused; lone CR refused; real binary refused; CRLF, mixed, none; empty file; a file holding only a newline; no trailing newline; link inside root pointing inside root reads without a prompt; ranged read returns whole-file sha256 and lineCount; SelfTestCoverageTests includes ("FileReadTools", "FileEditHelper") with FileRead named in that self-test.
- [ ] Lite gate green. Commit, push, merge into wip.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.

## Unit 3: Newline-aware matching and writing

- [ ] Undecodable files are refused at the read step, for every path that reads the file: engine, PatchEngine (ApplyReplace, Insert, Delete, ApplyRename, and the batch path), and both bridges. Byte-unchanged tests for each, including rename.
- [ ] Matching: match over newline-normalized text with an offset map back to the file, so an LF oldText matches CRLF and LF regions, including occurrence 0 in mixed files. Treat CRLF as one unit: a match never starts or ends between CR and LF, so no lone or doubled CR appears. Test oldText starting with LF and ending with CR.
- [ ] Overlap: non-overlapping (advance by match length, as both bridges and replace-all already do). Change both FindNthOccurrence copies. Tests with aaaa/aa at occurrence 0, 2 and 3.
- [ ] Writing: convert newText or content to the matched region's ending. Tie rule: a one-line match takes the line's ending; a multi-line match with mixed endings inside it takes the file's majority; a 50/50 tie takes CRLF (as the VS NormalizeLineEndings does); a file with no line ending takes LF. A lone CR is kept as-is and never converted.
- [ ] FileEditEngine.ApplyBatch rewrites edit text to CRLF if the file has any CRLF (lines 42, 68-70). Remove that, so batch edits use the per-region rule; test a batch on a file with LF and CRLF regions.
- [ ] Rename and regex delete: a regex with \\n still misses CRLF, stated as unchanged or normalized, with a test that rename and regex delete keep CRLF bytes.
- [ ] Normalize batches in both bridges too (VS Code fileEdit.ts uses plain indexOf).
- [ ] The VS engine's regex path (replaceInFiles) is out of scope, stated in the docs.
- [ ] Shared cases: the data file lives in external/IdeHelpers (readable by the submodule alone), and the Core and VS Code tests load it from the superproject through a stated path. The conformance harness (protocol.md:105) answers with a refusal, so it cannot run them.
- [ ] Tests: LF on CRLF; CRLF on LF; mixed file at occurrence 0 and N; insert before and after with LF content on CRLF; insert anchor spanning CRLF with an LF anchor; delete of a multi-line pattern; untouched lines byte-identical; one-line oldText with multi-line newText; lone CR; UTF-16 BE with BOM kept in each bridge; dry run and apply counts equal to exact expected values (EditResult.LinesChanged is derived from oldText, so assert the match count too); the offset map with several CRLFs before the match; aaaa/aa overlap; undecodable file unchanged.
- [ ] Submodule: same-named branch in external/IdeHelpers, commit, push the submodule first, merge it into its wip, then update the superproject pointer.
- [ ] Lite gate green. Own commit, push, merge into wip.

- [ ] Write the failing test and record the red run.
- [ ] Implement until the test passes.
- [ ] Check the changed code for smells, SOLID and single-responsibility problems, and performance issues. Fix what you find.
- [ ] Run the lite gate, every step, with only the affected test projects. Not the full gate: that runs only before a PR.
- [ ] For each submodule the unit changed: merge the submodule's branch in the main checkout into the unit's submodule branch, retest, push that branch, and merge it into the submodule's branch in the main checkout, without asking. Commit the new submodule commit in the unit. Never merge into main, dev or a protected branch.
- [ ] Commit the unit on the worktree branch.
- [ ] Merge the unit into the plan's branch and that branch into the main checkout's branch, and push both work branches, without asking. Never merge into main, dev or a protected branch.
- [ ] Build the changed projects in the main checkout before you go to another branch or worktree. On an error: fix it on the work branch, merge into the main checkout's branch again, and build again.
- [ ] Clean up the branch and worktree you leave, without asking: remove the worktree and delete the local branch once the worktree is clean and its commits are merged. Keep the plan's own branch and worktree until the plan is done.
