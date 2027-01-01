# file_edit renames .NET symbols through Roslyn
State: draft
Change: findSymbol replaces the listCodeElements lookup so locals and parameters are covered; units 1 and 2 become one red-then-green commit; the plan, generate, confirm, write pipeline and the reviewer findings are folded in.
Change: Add file_read as unit 1: a read-only tool returning a well-formed JSON payload (path, encoding, line endings, sha256, numbered lines, optional range) that the calling AI uses to build file_edit and rename calls. The later units renumber.
Change: Add a body-edit unit: replace text inside one method, scoped by findSymbol's start and end lines and guarded by file_read's sha256. findSymbol now also returns the end line of each declaration. Later units renumber.
Change: Honor the repo's preferred IDE (.claude/aidevhelpers.json) and support VS Code as well as Visual Studio: findSymbol and the rename and method-edit routes go to whichever IDE is picked, and the VS Code bridge gets findSymbol too. The VS-only refusals are removed.
Change: Fold in the Sonnet review and the answers: launch VS Code when it is preferred and not open; save all changed files after a confirmed rename; the generate-and-confirm flow is one shared flow for code_work and file_edit, split into its own unit. Units 2 and 3 merge, the submodule gets its own branch and push steps, the bridges get line-range replace, and the plan-hash and recovery rules are added. Undo is verified per IDE, not assumed.
Change: Fold in the Sonnet per-unit review and two answers: file_read prompts before reading outside the repo or approval roots; the generate flow runs automatically for a supported extension list (.cs, .fs, .py to start). Also: the preferred IDE is read from RepoConfig (.aidevhelpers\settings.json, with the legacy .claude file as fallback), the code_work confirm bug is fixed, and submodule steps are added where the bridges change.
Change: Folded in by the person: file_edit and file_read become a router that dispatches by file type to registered type helpers (text, .cs, .md). Markdown gets heading-aware edits. The router is unit 1; the rest renumber and depend on it.
Concurrency: c661d1a074f4

## Units

### Unit 1: File-type router and helper registry
Status: pending
Depends: none

- [ ] Define IFileTypeHelper: Extensions, Read (payload), Edit (dry run and apply), with planHash where the type supports confirm. Register helpers in DI (McpServiceCollectionExtensions) by extension.
- [ ] Router in file_read and file_edit: pick the registered provider by extension. When no provider is registered for the type, fall back to the basic editor (the current text engine), as decided. A provider that is registered but cannot run an operation (for example a .cs file with no IDE route) refuses that operation; it does not fall back to text.
- [ ] Text helper is the current engine behind the interface, unchanged in behaviour (regression tests against the current tests).
- [ ] Tests: registry lists helpers; router picks by extension, case-insensitively; a type with no provider falls back to the basic editor and produces the same result as today; a registered provider that cannot run an operation refuses it with a clear message and writes nothing; a basic-editor operation on a type with no provider never reports a semantic result; helper errors pass through.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 2: file_read with a prompt for outside roots
Status: pending
Depends: 1

- [ ] FileReadTools (read-only) with path, root, optional startLine and endLine, routed through the router. Register with .WithTools; add [ToolCategory], [SafeTool], a reason, and the BuiltInAllow decision. Add the docs/ide-bridge.md entry and the mcp-tools.md row.
- [ ] Root: the default is the locked repo root (add file_read to FileEditLockedRoot.RootToInject). A root outside the locked repo and approval roots prompts before the read. Change the ApprovalScope gate so an outside root asks; a refused prompt reads nothing.
- [ ] Reply JSON: path (full), encoding, bytes, sha256 of the file bytes, lineEndings (LF, CRLF, mixed or none), lineCount (a trailing newline does not add a line; an empty file is 0), range {startLine, endLine}, lines [{n, text}]. Text is returned without line endings.
- [ ] Decode strictly, with one shared BOM and encoding helper exposed from the engine's DetectEncoding. Refuse BOM-less non-UTF-8 (Latin-1) and real binaries instead of decoding with replacement characters.
- [ ] Size cap: a constant in serialized characters, measured on the final JSON. Over the cap, refuse and name the range to ask for.
- [ ] Tests: registration lists file_read; outside-root prompt and refusal; default root under a locked toolset; payload shape; sha256 matches disk; CRLF, mixed, none; empty file; no trailing newline; UTF-8 BOM; UTF-16 LE and BE; Latin-1 and BOM-less UTF-16 refused; a real binary refused; range bounds; just under and just over the cap; symlink or junction outside root.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 3: Newline normalization
Status: pending
Depends: 1, 2

- [ ] Single replace, insert and delete normalize LF input to the file's own line endings, in the engine text path, the VS bridge (external/IdeHelpers) and the VS Code bridge. Batch already does this through FileEditEngine.Newlines.
- [ ] State the rule for mixed files and lone CR.
- [ ] Tests: replace, insert and delete with LF input on a CRLF file, in the engine, the VS bridge and the VS Code bridge, plus a conformance fixture.
- [ ] Submodule: same-named branch in external/IdeHelpers, commit, push the submodule first, merge it to its wip, then update the superproject pointer.
- [ ] Lite gate green. Commit in its own group, push, merge into wip.

### Unit 4: Lookup contract and tests that parse real source
Status: pending
Depends: none

- [ ] Result: declarations[] with file, kind, containing type, name (must equal the requested name), line and column of the identifier, startLine and endLine. Range start is the first doc comment or attribute; end is the declaration's last token.
- [ ] Rename uses the entry the selector picks. Partial types and partial methods are one symbol with several declarations.
- [ ] Stub returns a wrong or empty result, so the tests fail on assertions.
- [ ] Cases run against real source through the shared Roslyn engine, in net10 and net48: plain declaration; attributed with XML doc; Color Color; name in a comment or string before the identifier; foo vs Foo; class with one and two constructors; two distinct same-named symbols; overloads; property; event; field; enum member; parameter; record positional parameter; lambda parameter; local function; lambda; out var; pattern; foreach; catch; query variable; generic type; partial class and partial method; @-escaped identifier; a file linked into two projects (one match); unsaved file. Assert exact lines for each.
- [ ] Core tests cover reply parsing and failure paths: ok false, no reply, timeout, file not in solution, malformed candidates. Assert the recorded call (action, full path, solutionPath, ide). Outside-root file refused before any bridge call.
- [ ] Merged with unit 5 as one commit: red then green, lite gate green.

### Unit 5: findSymbol in both IDEs
Status: pending
Depends: 1, 2, 3, 4

- [ ] Put the lookup in the shared Engines project. Register it in RoslynHelper.Shared and in the VS IdeActions.cs dispatch (external/IdeHelpers), with tests for each.
- [ ] Add findSymbol to RoslynRouting.Actions, ROSLYN_ACTIONS and conformance/roslyn-actions.json, with its roslynClient test.
- [ ] VS Code helper: refresh document text and the file list before findSymbol and renameSymbol (it caches MSBuildWorkspace). Test edit-on-disk-then-lookup.
- [ ] Dirty check in the router: ask the IDE for dirty documents before findSymbol and rename. Limit the check to solution files. The helper is not called when one is dirty.
- [ ] Dry run, unconfirmed and confirmed calls may launch the preferred IDE. Test that each launches only when none is open.
- [ ] Submodule steps as in unit 3. Lite gate green. Commit, push, merge into wip.

### Unit 6: Route .NET rename through the preferred IDE
Status: pending
Depends: 1, 2, 3, 4, 5

- [ ] Preferred IDE: RepoConfig.PreferredIde (.aidevhelpers\\settings.json), with the legacy .claude\\aidevhelpers.json read only when the new file is absent. Test both files existing and differing.
- [ ] Precedence: explicit ide or instancePid, then the preferred IDE, then the only open IDE. Change IIdeEditRouter.Resolve and IdeEditRouter.Decide to take ide and pid, and pass them to every CallRawAsync (replaceInFile, newSolution, addProjectItem, build, diagnostics). Helper routing passes ide=VsCode.
- [ ] Launch VS Code when preferred and not open: find it, start it on the folder, wait for the bridge and the Roslyn helper, handle a missing extension, workspace trust and timeout. Tests for each.
- [ ] Add confirm, ide, instancePid, planHash to file_edit's tool, FileEditRequest and EditResult. A first call without confirm returns planned true, symbol, files, planHash, and writes nothing. confirm applies to .cs rename only.
- [ ] planHash covers the file bytes, oldName, newName, selector and solution. Refuse on mismatch at confirm.
- [ ] The .cs type helper handles rename. Refuse a .cs rename with no router or applier, with no fall-through to text.
- [ ] Batch rename, wholeWordOnly false and replaceInComments true are refused before any launch. The toolset path keeps refusing rename, with a test.
- [ ] Dirty check across every planned file. Back up each planned file at confirm, after the hash check, and return the per-file backup list with restore steps. Refuse when any planned file resolves outside root.
- [ ] Save only the changed documents, then verify on disk that every listed file changed. A failed save is outcome unknown, with the changed list.
- [ ] newName: validate the identifier, refuse keywords and existing names, and refuse a rename that adds compile errors (diagnostics before and after, for both IDEs).
- [ ] Tests: planHash mismatch; dirty referencing file; planned file outside root; backups created and listed; listed files unchanged after apply; partial failure reports unknown; batch, wholeWordOnly false, replaceInComments refused before launch; explicit ide or instancePid beats the preference; save called for changed files only; dryRun returns the file list; confirm sends exactly one confirm true; .vb, .fs, .xaml refused with no bridge call; oldName not found; both IDEs open with preference unset and not running.
- [ ] Submodule steps as in unit 3. Lite gate and FileEditHelper and MCP Core tests green. Commit, push, merge into wip.

### Unit 7: Generate-and-confirm flow for code_work and file_edit
Status: pending
Depends: 1, 2, 3, 4, 5, 6

- [ ] One shared flow used by code_work and file_edit. Runs automatically for the supported extension list: .cs, .fs and .py to start (confirm the list before coding).
- [ ] The generated code goes back to the calling AI for confirm. The caller may change it; the change is written without a second confirm.
- [ ] Fix CodeWorkConfirm (draft.Content ?? content drops the caller's edits): prefer the returned content. Assert the altered bytes land on disk.
- [ ] Specify: the file_edit action or parameters, token storage and expiry, model type, the enable setting (code_work is off unless CodeWork:Enabled), handoff-to-chat behaviour, and the write path. Name the classes to extract.
- [ ] At generation store the file's sha256; refuse on mismatch at confirm.
- [ ] Detection produces altered true in the reply; assert it.
- [ ] Tests: wrong or reused token; line-ending-only difference; handoff with no generated content; model failure writes nothing; unchanged and altered; both tools use the shared flow.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 8: Method-scoped edit for .cs
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7

- [ ] file_edit editAction method: parameters (file, method, sha256, optional selector, confirm). sha256 is required; a missing one is refused. Accepted names include operators, conversion operators, indexers and destructors. Occurrence is not allowed in this mode.
- [ ] Use a new bridge action for the ranged replace. Do not add arguments to replaceInFile: an older bridge ignores unknown arguments and would edit the whole file. Send start and end line plus column; refuse if the action is missing.
- [ ] Both bridges check the dirty state before the write, and the check applies to existing .cs replaces too.
- [ ] The bridge checks sha256 of the disk bytes in the same call that writes. Test a change between dry run and confirm.
- [ ] Zero matches and several matches each get their own message and list the lines. Fields and types of the same name are refused.
- [ ] Dry run reply: planned true, matches, newText. Apply needs confirm true.
- [ ] Tests: edit lands only inside the method; two members on one line; expression-bodied; CRLF multi-line oldText; a match straddling the last line; stale sha256 refused; dirty file refused; non-.cs refused; dry run leaves the hash unchanged; same text inside and outside the method; confirm omitted writes nothing; each accepted kind; each bridge refusing a missing action.
- [ ] Submodule steps as in unit 3. Lite gate green. Commit, push, merge into wip.

### Unit 9: Markdown helper with heading-aware edits
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7, 8

- [ ] Check the dependency first with the dependency-selection skill: pick a maintained Markdown parser (for example Markdig) or write a small heading scanner; record the choice in this plan.
- [ ] Register the .md helper. file_read returns the heading outline (level, text, line, endLine) with the same payload shape as text, plus the sha256.
- [ ] Heading-aware edit: replace or insert the section under a heading, scoped by the heading's range (heading line to the line before the next heading of the same or higher level). Parameters: file, heading text, sha256, confirm. sha256 required.
- [ ] Exact-text replace inside the section's range; zero and several matches refused, listing the lines.
- [ ] Duplicate heading text: refuse and list the headings with their lines, unless a selector (line) is given.
- [ ] Dry run reply: planned true, the section range, newText. Apply needs confirm true.
- [ ] Tests: edit lands only in the section; a same heading text in another section is untouched; nested headings; a heading inside a fenced code block is not a heading; setext headings; CRLF file; stale sha256 refused; missing heading refused; dry run leaves the hash unchanged.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 10: Docs and refusal wording
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7, 8, 9

- [ ] Re-read each file and check its statements by reading it, not by grep alone: src/Common/src/Resources/mcp-tools.md (file_edit and file_read, the router, rename rule for .cs, method edit, markdown heading edits, preferred-IDE rule, confirm and planHash, generate flow, file_read row); docs/Host-MCP/file-edit-contract.md (row 20, lines 13, 25-33, 35, 44, 46-49); docs/Host-MCP/toolset-path-contract.md:33 (still refuses rename); docs/self_test.md:74; docs/ide-bridge.md:122; docs/features.md:18; FileEditTools.cs [Description] (lines 17-42); code_work tool descriptions.
- [ ] Error strings and their resx files: IdeVsCodeLaunchUnsupported and IdeEditNotAnswering (now wrong) and PlanIdeKindUnsupported (FileEditHelper/src/Resources/Strings.resx).
- [ ] CHANGELOG entry. Undo stays unverified until the live check confirms it.
- [ ] DocsMatchCodeTests passes. Lite gate green. Commit, push, merge into wip.

### Unit 11: Gate, install, live check, both IDEs
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10

- [ ] Lite gate green. Commit. Merge into local wip (no PR).
- [ ] Installers: scripts/update-vs-extension.ps1 (VS extension), scripts/update-vscode-extension.ps1 (VS Code), and the MCP server and bundled Roslyn helpers. Save the previous packages before installing.
- [ ] Before closing any AiDevHelpers.MCP process, list the other open sessions that use it and say so. Close only with the person's yes in chat.
- [ ] Scratch solution under F:\\scratch\\: its own git repo, two projects, a string-literal copy of the name, an unrelated same-named identifier, a repeated line inside and outside a method. Plus a markdown file with duplicate headings.
- [ ] Set the preferred IDE with set_agent_preference or the preferred-IDE tool (not the legacy file). Run both IDEs. Assert which IDE (pid) handled each call.
- [ ] Cases: VS Code not open, launched by the call; both IDEs open on one solution; file_read; the generate flow; rename dry run (hashes unchanged, both files named), then apply (reference changed, string and unrelated identifier unchanged, repeated line untouched, solution builds); a method edit; a markdown section edit.
- [ ] Negative: dirty referencing file refused; stale hash refused after an external change; overload selection; local rename; rename with confirm omitted writes nothing; duplicate markdown heading refused.
- [ ] Recovery per route: test backup restore or git recovery for each route, and document only what passes.
- [ ] Check the expected text on disk in every changed file, with all documents saved.
- [ ] Record the reply in this plan. Correct the docs. Commit and merge into wip. If a check fails, mark the unit blocked, record the failure, and stop.
- [ ] Done when all of these pass.
