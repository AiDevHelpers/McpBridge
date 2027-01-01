# File-type router, file_read, and newline matching
State: draft
Concurrency: 9aeb3a5fecbc

## Units

### Unit 1: File-type router with registered providers
Status: pending
Depends: none

- [ ] Define IFileTypeHelper in FileEditHelper: Extensions, and CanHandle(action, parameters). A provider claims only the actions it runs; anything else falls back to the current path. Duplicate extension registration throws.
- [ ] Router at FileEditService.ExecuteAsync. PatchEngine has two entry points that skip it today: PatchEngine.cs:51 builds its own FileEditPlanner, and PatchEngine.ApplyAsync (PatchEngine.cs:56, used by SimpleModelServerInterceptorService) writes directly. Route both through the router, or delete the direct path, and test each through the interceptor.
- [ ] Name the router type and the layers its callers enter (FileEditService.ExecuteAsync for FileEditRequest; FileEditPlanner.ApplyAsync for EditOperation). Register the router in DI.
- [ ] Create is FileEditPlanner.CreateAsync. Rollback dispatches on targetFilePath; create on filePath. State both.
- [ ] No claiming provider: the current behaviour. FileEditPlanner.RequiresIde routes .cs, .fs, .vb, .csproj, .fsproj, .vbproj, .props, .targets, .slnx, .sln, .xaml and .resx through the IDE. A registered provider never bypasses IDE routing.
- [ ] Read fallback: a type with no read provider uses the text reader.
- [ ] Unknown actions (method, section) reach the router; the legacy switch's UnknownAction default is kept for actions no provider claims.
- [ ] Tests with fake registered helpers: a claiming helper is invoked and the legacy path is not; a helper whose CanHandle is false falls back; a provider on a .cs file still gets IDE routing; the read fallback picks the text reader; every legacy action on .md (apply, delete, rename, create, rollback) behaves as today; duplicate registration throws; case-insensitive pick; no extension; multi-dot name; fix_code and code_work confirm reach the router (a fake helper is the one invoked); the reply fields asserted exactly.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 2: file_read over HTTP, with a prompt for outside roots
Status: pending
Depends: 1

- [ ] Scope: the HTTP transport only. Stdio is removed from the server (the shim relays to HTTP).
- [ ] FileReadTools (read-only) routed through the router. Register with .WithTools; add [ToolCategory], a reason, and BuiltInAllow. Docs rows in docs/ide-bridge.md and src/Common/src/Resources/mcp-tools.md are added here, so DocsMatchCodeTests passes.
- [ ] Gate: a [SafeTool] read or file_edit with a root outside the locked repo and approval roots prompts. Change the live filter (McpServiceCollectionExtensions.cs:317) and ApprovalScope.GateAsks so a Low read or write with an outside path asks. Other Low tools keep their behaviour: test that script_run and the other Low tools do not newly prompt.
- [ ] Resolve links (junctions and symlinks) and relative paths joined with root in the gate. Decide per case: an absolute or .. path outside root prompts; a link inside root that points outside prompts; WorkspacePathGuard refuses what is still outside after approval. State the rule for each case in the docs.
- [ ] Locked repo root is added to ourRoots, so a locked, unindexed repo never prompts on its own files.
- [ ] With no approval channel, the gate refuses an outside root with an explicit branch (not a skipped block).
- [ ] Trusted additionalDirectories ask once: stated in the docs.
- [ ] Root: an omitted root gets the locked repo root (add file_read to FileEditLockedRoot.RootToInject). A passed root is not overwritten.
- [ ] Reply JSON: path (full), encoding, bytes, sha256 of the whole file, lineEndings (LF, CRLF, mixed, none), lineCount (a trailing newline adds no line; empty is 0), range {startLine, endLine}, lines [{n, text}]. sha256 and lineCount describe the whole file when a range is given.
- [ ] Size cap: a stated number of serialized characters, below the smallest AgentFormatting.Fit budget, so a just-under reply arrives whole through the pipeline.
- [ ] BOM and encoding: extract the BOM helper from FileEditEngine.DetectEncoding (private and not strict today), add UTF-32 first (FF FE 00 00 is not UTF-16 LE), and use strict decoders on every read path. The copies in PatchEngine and both bridges switch to it.
- [ ] Tests through the real pipeline (not ApprovalScope alone): registration; BuiltInAllow contains file_read; outside-root prompt, denial reads nothing, and a file_edit outside-root denial writes nothing (rollback and create included); a symlinked file and a junction pointing outside; a relative path through a junction; an omitted root; a passed root not overwritten; an absolute and a .. path; startLine 0, past EOF, endLine before startLine, endLine past EOF, a single bound, missing file, directory; UTF-8 BOM; UTF-16 LE and BE; UTF-32; Latin-1 and BOM-less UTF-16 refused; lone CR refused; a real binary refused; CRLF, mixed, none; empty file; no trailing newline; size just under and over the cap; sha256 equals the hash the method and markdown edits use.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 3: Newline-aware matching and writing
Status: pending
Depends: 1, 2

- [ ] Matching: match over newline-normalized text with an offset map back to the file, so an LF oldText matches CRLF and LF regions alike, including occurrence 0 in mixed files.
- [ ] Occurrence and overlap: pick one rule for overlapping matches and make the engine, the VS bridge and the VS Code bridge use it (today FindNthOccurrence advances by 1 and the bridges advance by the match length). Add an aaaa/aa case.
- [ ] Writing: convert newText or content to the matched region's ending. Tie rule: a one-line match takes the line's ending, else the file's majority ending. A lone CR is kept as-is and never converted.
- [ ] Undecodable files are refused on every write path (engine, PatchEngine ApplyReplace, Insert and Delete, both bridges), with a byte-unchanged test. Latin-1 and binary files are never rewritten with replacement characters.
- [ ] Normalize batches in both bridges too (VS Code fileEdit.ts uses plain indexOf), not only in the engine.
- [ ] The VS engine's regex path (replaceInFiles) is out of scope, stated in the docs.
- [ ] Shared cases: a data file, in a location both the Core tests and the IdeHelpers submodule can read (name the path), loaded by the engine tests and by each bridge's unit tests. The conformance harness (protocol.md:105) answers with a refusal, so it cannot run them.
- [ ] Tests: LF on CRLF; CRLF on LF; mixed file at occurrence 0 and N; insert before and after with LF content on CRLF; insert anchor spanning CRLF with an LF anchor; delete of a multi-line pattern; untouched lines byte-identical; one-line oldText with multi-line newText; lone CR; UTF-16 BE with BOM kept in each bridge; dry run and apply counts equal; the offset map with several CRLFs before the match; aaaa/aa overlap; undecodable file unchanged.
- [ ] Submodule: same-named branch in external/IdeHelpers, commit, push the submodule first, merge it into its wip, then update the superproject pointer.
- [ ] Lite gate green. Own commit, push, merge into wip.
