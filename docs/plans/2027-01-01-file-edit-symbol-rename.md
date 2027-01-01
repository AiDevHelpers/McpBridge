# file_edit renames .NET symbols through Roslyn
State: draft
Change: findSymbol replaces the listCodeElements lookup so locals and parameters are covered; units 1 and 2 become one red-then-green commit; the plan, generate, confirm, write pipeline and the reviewer findings are folded in.
Change: Add file_read as unit 1: a read-only tool returning a well-formed JSON payload (path, encoding, line endings, sha256, numbered lines, optional range) that the calling AI uses to build file_edit and rename calls. The later units renumber.
Change: Add a body-edit unit: replace text inside one method, scoped by findSymbol's start and end lines and guarded by file_read's sha256. findSymbol now also returns the end line of each declaration. Later units renumber.
Change: Honor the repo's preferred IDE (.claude/aidevhelpers.json) and support VS Code as well as Visual Studio: findSymbol and the rename and method-edit routes go to whichever IDE is picked, and the VS Code bridge gets findSymbol too. The VS-only refusals are removed.
Change: Fold in the Sonnet review and the answers: launch VS Code when it is preferred and not open; save all changed files after a confirmed rename; the generate-and-confirm flow is one shared flow for code_work and file_edit, split into its own unit. Units 2 and 3 merge, the submodule gets its own branch and push steps, the bridges get line-range replace, and the plan-hash and recovery rules are added. Undo is verified per IDE, not assumed.
Change: Fold in the Sonnet per-unit review and two answers: file_read prompts before reading outside the repo or approval roots; the generate flow runs automatically for a supported extension list (.cs, .fs, .py to start). Also: the preferred IDE is read from RepoConfig (.aidevhelpers\settings.json, with the legacy .claude file as fallback), the code_work confirm bug is fixed, and submodule steps are added where the bridges change.

## Units

### Unit 1: file_read with a prompt for outside roots
Status: pending

- [ ] Add FileReadTools (read-only) with path, root, optional startLine and endLine. Register it in McpServiceCollectionExtensions (.WithTools), add [ToolCategory], [SafeTool], a reason, and the ClaudeUserSettings.BuiltInAllow decision. Add the docs/ide-bridge.md entry and the mcp-tools.md row.
- [ ] Root: the default is the locked repo root (add file_read to FileEditLockedRoot.RootToInject). A root outside the locked repo and approval roots prompts before the read (decided). Change the ApprovalScope gate so an outside root asks, and test that a refused prompt reads nothing.
- [ ] Reply JSON: path (full), encoding, bytes, sha256 of the file bytes, lineEndings (LF, CRLF, mixed or none), lineCount (a trailing newline does not add a line; an empty file is 0), range {startLine, endLine}, lines [{n, text}]. Text is returned without line endings.
- [ ] Decode strictly, with one shared BOM and encoding helper exposed from the engine's DetectEncoding. Refuse a BOM-less non-UTF-8 file (Latin-1) and a real binary instead of decoding with replacement characters.
- [ ] Size cap: a constant in serialized characters, measured on the final JSON. Over the cap, refuse and name the range to ask for.
- [ ] Tests: registration lists file_read; outside-root prompt and refusal; default root under a locked toolset; payload shape; sha256 matches disk; CRLF, mixed, none; empty file; no trailing newline; UTF-8 BOM; UTF-16 LE and BE; Latin-1 and BOM-less UTF-16 refused; a real binary refused; range bounds; a small range of a file over the cap; just under and just over the cap; symlink or junction outside root.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 2: Newline normalization
Status: pending

- [ ] Single replace, insert and delete normalize LF input to the file's own line endings, in the engine text path, the VS bridge (external/IdeHelpers) and the VS Code bridge. Batch already does this through FileEditEngine.Newlines.
- [ ] State the rule for mixed files and lone CR.
- [ ] Tests: replace, insert and delete with LF input on a CRLF file, in the engine, the VS bridge and the VS Code bridge, plus a conformance fixture.
- [ ] Submodule: same-named branch in external/IdeHelpers, commit, push the submodule first, merge it to its wip, then update the superproject pointer.
- [ ] Lite gate green. Commit in its own group, push, merge into wip.

### Unit 3: Lookup contract and tests that parse real source
Status: pending

- [ ] Result: declarations[] with file, kind, containing type, name (must equal the requested name), line and column of the identifier, startLine and endLine. Range start is the first doc comment or attribute; end is the declaration's last token. Expression-bodied members, fields and enum members have no closing brace, so the rule is by last token.
- [ ] Rename uses the entry the selector picks. Partial types and partial methods are one symbol with several declarations.
- [ ] Add a stub that returns a wrong or empty result, so the tests fail on assertions.
- [ ] Cases run against real source through the shared Roslyn engine, in net10 and net48: plain declaration; attributed declaration with XML doc; Color Color; name in a comment or string before the identifier; foo vs Foo; class with one and two constructors; two distinct same-named symbols (two candidates with kind and line); overloads; property; event; field; enum member; parameter; record positional parameter; lambda parameter; local function; lambda; out var; pattern; foreach; catch; query variable; generic type; partial class and partial method; @-escaped identifier; a file linked into two projects (one match); unsaved file. Assert exact line numbers for each shape.
- [ ] Core tests cover parsing of the reply and failure paths: ok false, no reply, timeout, file not in solution, malformed candidates (each passes the error through). Assert the recorded call: action, full path, solutionPath, ide. Outside-root file refused before any bridge call.
- [ ] Merged with unit 3 as one commit: red then green, lite gate green.

### Unit 4: findSymbol in both IDEs
Status: pending

- [ ] Put the lookup in the shared Engines project. Register it in RoslynHelper.Shared and in the VS IdeActions.cs dispatch (external/IdeHelpers), with tests for each. RoslynRouting.Decide sends only VsCode to a helper, so VS needs its own registration.
- [ ] Add findSymbol to RoslynRouting.Actions, ROSLYN_ACTIONS, and conformance/roslyn-actions.json (the list the helper, Bridge and VS Code client are checked against), with its roslynClient test.
- [ ] VS Code helper: refresh document text and the file list before findSymbol and renameSymbol. It caches MSBuildWorkspace, so test edit-on-disk-then-lookup.
- [ ] Dirty check in the router: ask the IDE for dirty documents (VS has dirtyDocuments) before findSymbol and rename. The helper is not called when a solution file is dirty. Limit the check to solution files.
- [ ] Dry run, unconfirmed and confirmed calls may launch the preferred IDE (decided). Test that each path launches the preferred IDE only when none is open.
- [ ] Submodule steps as in unit 2. Lite gate green. Commit, push, merge into wip.

### Unit 5: Route .NET rename through the preferred IDE
Status: pending

- [ ] Preferred IDE: RepoConfig.PreferredIde (.aidevhelpers\\settings.json), with the legacy .claude\\aidevhelpers.json read only when the new file is absent. Test the case where both files exist and differ.
- [ ] Precedence: explicit ide or instancePid, then the preferred IDE, then the only open IDE. Change IIdeEditRouter.Resolve and IdeEditRouter.Decide to take ide and pid, and pass the chosen ide and pid to every CallRawAsync (replaceInFile, newSolution, addProjectItem, build, diagnostics). Helper routing passes ide=VsCode.
- [ ] Launch VS Code when preferred and not open (decided): find VS Code, start it on the folder, wait for the bridge and the Roslyn helper, and handle a missing extension, workspace trust and timeout. Tests for each.
- [ ] Add confirm, ide, instancePid, planHash to file_edit's tool, FileEditRequest and EditResult. A first call without confirm returns planned true, symbol, files, planHash, and writes nothing. confirm applies to .cs rename only.
- [ ] planHash covers the file bytes, oldName, newName, selector and solution. Refuse on mismatch at confirm.
- [ ] Branch .cs rename before the engine dry run in FileEditPlanner.ApplyAsync. Refuse a .cs rename with no router or applier, instead of falling through to the text engine.
- [ ] Allow RenameOperation in IdeRouted for .cs only. Other .NET extensions stay refused, no text fallback. Batch rename, wholeWordOnly false and replaceInComments true are refused before any launch. The toolset path keeps refusing rename, with a test.
- [ ] Dirty check across every planned file. Back up each planned file at confirm, after the hash check, and return the per-file backup list with restore steps. Refuse when any planned file resolves outside root.
- [ ] Save only the changed documents, then verify on disk that every listed file changed. A failed save is outcome unknown, with the changed list.
- [ ] newName: validate the identifier, refuse keywords and existing names, and refuse a rename that adds compile errors (diagnostics before and after, in the engine, for both IDEs).
- [ ] Tests: planHash mismatch; dirty referencing file; planned file outside root; backups created and listed; listed files unchanged after apply; partial failure reports unknown; batch rename, wholeWordOnly false and replaceInComments refused before launch; explicit ide or instancePid beats the preference; save called for changed files only; dryRun calls the applier and returns the file list; confirm sends exactly one confirm true; .vb, .fs, .xaml refused with no bridge call; oldName not found; both IDEs open with preference unset and with preference not running.
- [ ] Submodule steps as in unit 2. Lite gate and FileEditHelper and MCP Core tests green. Commit, push, merge into wip.

### Unit 6: Generate-and-confirm flow for code_work and file_edit
Status: pending

- [ ] One shared flow used by code_work and file_edit. It runs automatically for a supported extension list: .cs, .fs and .py to start (decided; confirm the list before coding).
- [ ] The generated code goes back to the calling AI for confirm. The caller may change it, and the change is written without a second confirm.
- [ ] Fix the bug in CodeWorkConfirm (draft.Content ?? content drops the caller's edits): prefer the returned content. Assert the altered bytes are what land on disk.
- [ ] Specify: the file_edit action or parameters, token storage and expiry, the model type, the enable setting (code_work is off unless CodeWork:Enabled), handoff-to-chat behaviour, and the write path for .cs. Name the classes to extract.
- [ ] At generation store the file's sha256. Refuse on mismatch at confirm, so edits made in between are not overwritten.
- [ ] Detection produces altered true in the reply; assert it.
- [ ] Tests: wrong or reused token; line-ending-only difference; handoff draft with no generated content; model failure writes nothing; unchanged and altered code; code_work and file_edit both use the shared flow.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 7: Method-scoped edit
Status: pending

- [ ] file_edit editAction method: parameters named (file, method, sha256, optional selector, confirm). sha256 is required; a missing one is refused. Accepted names include operators, conversion operators, indexers and destructors; occurrence is not allowed in this mode.
- [ ] Use a new bridge action for the ranged replace. Do not add arguments to replaceInFile: an older bridge ignores unknown arguments and would edit the whole file. Send start and end line plus column, and refuse in the bridge if the action is missing.
- [ ] Both bridges (VS and VS Code) check the dirty state before the write, and apply the check to existing .cs replaces too.
- [ ] The bridge checks sha256 of the disk bytes in the same call that writes. Test a change between dry run and confirm.
- [ ] Zero matches, and several matches, each get their own message and list the lines. Fields and types of the same name are refused.
- [ ] Dry run reply: planned true, matches, newText. Apply needs confirm true.
- [ ] Tests: edit lands only inside the method; two members on one line; an expression-bodied method; CRLF multi-line oldText; a match straddling the last line; stale sha256 refused; dirty file refused; non-.cs refused; dry run leaves the hash unchanged; the same text inside and outside the method; confirm omitted writes nothing; each accepted kind; each bridge refusing a missing action.
- [ ] Submodule steps as in unit 2. Lite gate green. Commit, push, merge into wip.

### Unit 8: Docs and refusal wording
Status: pending

- [ ] Re-read each file below and check its statements by reading it, not by grep alone: src/Common/src/Resources/mcp-tools.md (file_edit, rename rule for .cs, method edit, preferred-IDE rule, confirm and planHash, generate flow, file_read row); docs/Host-MCP/file-edit-contract.md (row 20, lines 13, 25-33, 35, 44, 46-49: confirm rule, backups, other files changed, planned reply, method edit); docs/Host-MCP/toolset-path-contract.md:33 (still refuses rename); docs/self_test.md:74; docs/ide-bridge.md:122 (findSymbol, file_read, the new action); docs/features.md:18; FileEditTools.cs [Description] (lines 17-42); code_work tool descriptions.
- [ ] Error strings and their resx files: IdeVsCodeLaunchUnsupported and IdeEditNotAnswering (now wrong) and PlanIdeKindUnsupported (in FileEditHelper/src/Resources/Strings.resx).
- [ ] Add a CHANGELOG entry. Undo stays stated as unverified until unit 8 checks it.
- [ ] DocsMatchCodeTests passes. Lite gate green. Commit, push, merge into wip.

### Unit 9: Gate, install, live check, both IDEs
Status: pending

- [ ] Lite gate green. Commit. Merge into local wip (no PR).
- [ ] Installers: scripts/update-vs-extension.ps1 for the VS extension, scripts/update-vscode-extension.ps1 for VS Code, and the MCP server and bundled Roslyn helpers. Save the previous packages before installing, so a reinstall is possible.
- [ ] Before closing any AiDevHelpers.MCP process, list the other open sessions that use it and say so. Close only with the person's yes in chat.
- [ ] Scratch solution: a new folder under F:\\scratch\\ with its own git repo, two projects, a string-literal copy of the name, an unrelated same-named identifier, a repeated line inside and outside a method.
- [ ] Set the preferred IDE with set_agent_preference or the preferred-IDE tool (not the legacy file). Run both IDEs. Assert which IDE (pid) handled each call.
- [ ] Cases: VS Code not open, launched by the call; both IDEs open on one solution; file_read; the generate flow; rename dry run (hashes unchanged, reply names both files), then apply (reference changed, string and unrelated identifier unchanged, repeated line untouched, solution builds); one method edit.
- [ ] Negative: dirty referencing file refused; file_read, then an external change, then a method edit (stale hash refused); overload selection; local rename; rename with confirm omitted writes nothing.
- [ ] Recovery per route: a VS Code rename and both replaceInFile writes go to disk, so IDE undo is likely unavailable. Test the backup restore or git recovery for each route, and document only what passes.
- [ ] Check the expected text on disk in every changed file, with all documents saved.
- [ ] Record the reply in this plan. Correct the docs from it. Commit and merge into wip. If a check fails, mark the unit blocked, record the failure, and stop.
- [ ] Done when all of these pass.
