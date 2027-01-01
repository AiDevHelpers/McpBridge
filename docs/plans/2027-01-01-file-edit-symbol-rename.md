# file_edit renames .NET symbols through Roslyn
State: draft
Change: findSymbol replaces the listCodeElements lookup so locals and parameters are covered; units 1 and 2 become one red-then-green commit; the plan, generate, confirm, write pipeline and the reviewer findings are folded in.
Change: Add file_read as unit 1: a read-only tool returning a well-formed JSON payload (path, encoding, line endings, sha256, numbered lines, optional range) that the calling AI uses to build file_edit and rename calls. The later units renumber.
Change: Add a body-edit unit: replace text inside one method, scoped by findSymbol's start and end lines and guarded by file_read's sha256. findSymbol now also returns the end line of each declaration. Later units renumber.
Change: Honor the repo's preferred IDE (.claude/aidevhelpers.json) and support VS Code as well as Visual Studio: findSymbol and the rename and method-edit routes go to whichever IDE is picked, and the VS Code bridge gets findSymbol too. The VS-only refusals are removed.
Change: Fold in the Sonnet review and the answers: launch VS Code when it is preferred and not open; save all changed files after a confirmed rename; the generate-and-confirm flow is one shared flow for code_work and file_edit, split into its own unit. Units 2 and 3 merge, the submodule gets its own branch and push steps, the bridges get line-range replace, and the plan-hash and recovery rules are added. Undo is verified per IDE, not assumed.
Change: Fold in the Sonnet per-unit review and two answers: file_read prompts before reading outside the repo or approval roots; the generate flow runs automatically for a supported extension list (.cs, .fs, .py to start). Also: the preferred IDE is read from RepoConfig (.aidevhelpers\settings.json, with the legacy .claude file as fallback), the code_work confirm bug is fixed, and submodule steps are added where the bridges change.
Change: Folded in by the person: file_edit and file_read become a router that dispatches by file type to registered type helpers (text, .cs, .md). Markdown gets heading-aware edits. The router is unit 1; the rest renumber and depend on it.
Change: Folded in the per-unit review and answers: exact newText or content is written as given and generation runs only when no code is supplied; with CodeWork off, file_edit asks the user to turn it on instead of generating; the plan targets HTTP only (stdio removal is a separate plan); the router moves to the service level and the fallback keeps IDE routing for .csproj, .vb and the other .NET files; file_read's root check and gate are fixed in the live pipeline; the rename contract gets a selector, planHash over all planned files, and compile-error checks; the markdown contract is defined.
Concurrency: 09346c14640c

## Units

### Unit 1: File-type router at the service level
Status: pending
Depends: none

- [ ] Define IFileTypeHelper (Extensions, Read, Edit; planHash where confirm applies) in FileEditHelper. Register helpers by extension in DI. Duplicate registration throws.
- [ ] Route at FileEditService.ExecuteAsync, so code_work confirm, fix_code and the plan executor go through the router too. file_edit, file_read, rollback (backupPath and targetFilePath) and create (FileEditService.CreateAsync) each state how they dispatch.
- [ ] No provider for the type: fall back to FileEditService plus FileEditPlanner, the current behaviour. DotNetExtensions keep their IDE routing (.csproj, .vb, .xaml, .resx, .sln, .cs), never the raw engine.
- [ ] A registered provider that cannot run an operation refuses it with a clear message and writes nothing.
- [ ] Tests: registry lists helpers; duplicate registration throws; router picks by extension, case-insensitively; a type with no provider gives the same result as today; .csproj and .vb edits with a router still go through the applier; rollback and create dispatch as stated; the reply fields are asserted exactly.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 2: file_read over HTTP with a prompt for outside roots
Status: pending
Depends: 1

- [ ] Scope: the HTTP transport only. stdio removal is a separate plan and not in this one.
- [ ] FileReadTools (read-only) with path, root, startLine, endLine; routed through the router. Register with .WithTools; add [ToolCategory], a reason, and the BuiltInAllow decision. The ClaudeUserSettings change only affects machines with no settings file (SeedIfMissing); note that existing users still get Claude Code's own prompt.
- [ ] Root check inside the tool, and in the live pipeline: change the inline filter in McpServiceCollectionExtensions (about line 317) so a [SafeTool] read with an outside root reaches the gate. A root outside the locked repo and the approval roots prompts before the read. Resolve links (junctions, symlinks) before the check.
- [ ] Locked root default: add file_read to FileEditLockedRoot.RootToInject.
- [ ] Reply JSON: path (full), encoding, bytes, sha256 of the whole file, lineEndings (LF, CRLF, mixed, none), lineCount (a trailing newline does not add a line; an empty file is 0), range {startLine, endLine}, lines [{n, text}]. State that sha256 and lineCount describe the whole file when a range is given.
- [ ] Decode strictly with the engine's shared BOM helper. Refuse BOM-less non-UTF-8 (Latin-1), lone CR and real binaries, instead of replacement characters.
- [ ] Size cap: a constant in serialized characters, measured on the final JSON. Over the cap, refuse and name the range to ask for.
- [ ] Tests through the real pipeline (not ApprovalScope alone): registration; outside-root prompt and refusal; junction inside root pointing outside is prompted; root injection when the caller passes root; startLine 0, startLine past EOF, endLine before startLine, endLine past EOF, a single bound, missing file, directory path; UTF-8 BOM; UTF-16 LE, BE and UTF-32 BOM; Latin-1 and BOM-less UTF-16 refused; a real binary refused; CRLF, mixed, none; empty file; no trailing newline; size just under and over the cap.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 3: Newline normalization
Status: pending
Depends: 1

- [ ] Exact text is tried first. Normalize only when it does not match, so a mixed file keeps matching LF regions (Newlines() picks CRLF today when any CRLF exists). Define mixed and lone CR.
- [ ] Single replace, insert and delete handle LF input on a CRLF file, in the engine text path, the VS bridge (external/IdeHelpers) and the VS Code bridge. Batch already normalizes through FileEditEngine.Newlines.
- [ ] occurrence and match counts are the same in the engine dry run and in both bridges. Shared cases, including occurrence N, go in the conformance fixture, and all three run against it.
- [ ] Tests: LF on CRLF; CRLF on LF; delete of a multi-line pattern; untouched lines byte-identical; mixed file; lone CR; UTF-16 file.
- [ ] Submodule: same-named branch in external/IdeHelpers, commit, push the submodule first, merge it into its wip, then update the superproject pointer.
- [ ] Lite gate green. Commit in its own group, push, merge into wip.

### Unit 4: Lookup contract and tests that parse real source
Status: pending
Depends: 1

- [ ] Define the selector: line, column, containingType, kind. Omitted with several matches, refuse and list each candidate.
- [ ] Result: declarations[] with file, kind, containing type, name (must equal the requested name), line and column of the identifier, startLine, endLine, startColumn and endColumn. Range start is the first doc comment or attribute; end is the declaration's last token.
- [ ] Partial types and partial methods are one symbol with several declarations.
- [ ] Stub returns a wrong or empty result, so the tests fail on assertions.
- [ ] Cases run against real source through the shared Roslyn engine, in net10 and net48: plain declaration; attributed with XML doc; Color Color; name in a comment or string before the identifier; foo vs Foo; class with one and two constructors; two distinct same-named symbols; overloads; property; event; field; enum member; parameter; plain local; local const; record positional parameter; lambda parameter; local function; lambda; out var; pattern; foreach; catch; query variable; tuple element; type parameter; generic type; partial class and partial method; explicit interface implementation; @-escaped identifier; name inside an inactive #if; generated file; a constructor-less type; a file linked into two projects (one match); name not found. Assert exact lines for each.
- [ ] Unsaved file: the dirty refusal is the router's (unit 5), and the engine test asserts it never sees the buffer.
- [ ] Core: the class that calls findSymbol and parses the reply is named in this unit; it passes ide from the precedence rule in unit 6. Tests cover reply parsing and failure paths: ok false, no reply, timeout, file not in solution, malformed candidates. Assert the recorded call (action, full path, solutionPath, ide). Outside-root file refused before any bridge call.
- [ ] Merged with unit 5 as one commit: red then green, lite gate green.

### Unit 5: findSymbol in both IDEs
Status: pending
Depends: 1, 3, 4

- [ ] Put the lookup in the shared Engines project. Register it in RoslynHelper.Shared and in the VS IdeActions.cs dispatch (external/IdeHelpers), off the UI thread in TryInvokeAsync, with tests for each.
- [ ] Add findSymbol to RoslynRouting.Actions, ROSLYN_ACTIONS and conformance/roslyn-actions.json, with its roslynClient test. The VS Code extension's ideActions forwards it to the helper; test that the path reaches the helper.
- [ ] Add the docs/ide-bridge.md entry in this unit (DocsMatchCodeTests reads the action labels).
- [ ] VS Code helper: refresh document text and the file list before findSymbol and renameSymbol (it caches MSBuildWorkspace). Tests: edit on disk then lookup; an added file; a deleted file; a changed csproj.
- [ ] Dirty check in the router: ask the IDE for dirty documents (VS dirtyDocuments) before findSymbol and rename; limit to solution files. A dirtyDocuments call that fails or times out refuses. A dirty non-solution file does not block.
- [ ] Launch: when the preferred IDE has not opened the solution, the call launches it. Dry run, unconfirmed and confirmed calls may launch it; this replaces the old rule that a dry run never launches, and the comments and docs that state the old rule are updated here.
- [ ] Submodule steps as in unit 3. Lite gate green. Commit, push, merge into wip.

### Unit 6: Route .NET rename through the preferred IDE
Status: pending
Depends: 1, 3, 4, 5

- [ ] Preferred IDE: RepoConfig.PreferredIde (.aidevhelpers\\settings.json), with the legacy .claude\\aidevhelpers.json read only when the new file is absent. Switch IdeBridgeClient.RepoPreferredIde, ProjectTools, PackageUpdateCoordinator and OutputService to RepoConfig too, and the PreferredIdeTools descriptions. Test both files existing and differing.
- [ ] Precedence table, each row tested: explicit ide or instancePid wins; else the preferred IDE (launched if it has not opened the solution); else the only open IDE; else two open with no preference is refused; else none open launches nothing and refuses.
- [ ] Change IIdeEditRouter.Resolve and IdeEditRouter.Decide to take ide and pid, and pass them to every CallRawAsync (replaceInFile, newSolution, addProjectItem, build, diagnostics, findSymbol). Helper routing passes ide=VsCode.
- [ ] VS Code launch when preferred and not open: find it, start it on the folder, wait for the bridge and the Roslyn helper, handle a missing extension, workspace trust and timeout. Tests for each.
- [ ] Add confirm, ide, instancePid, planHash to file_edit's tool, FileEditRequest and EditResult. A first call without confirm returns planned true, symbol, files, planHash, and writes nothing. confirm applies to this rename only; on every other action it is ignored with a message, and a test asserts that.
- [ ] planHash covers the sorted list of planned files with each file's bytes, plus oldName, newName, selector and solution. Confirm recomputes the file set and refuses if it differs from the reviewed one. Tests for both.
- [ ] Compile errors: the renameSymbol action computes diagnostics on the in-memory renamed solution, in both engines, before apply. No undo is assumed.
- [ ] newName: validate the identifier; refuse keywords, @-escaped and equal-to-oldName names. "Existing name" means a Roslyn conflict check in the same scope; tests for an overload, a shadowing local and a member clash.
- [ ] Per IDE writes: VS saves only the changed documents after TryApplyChanges, then verifies. VS Code writes straight to disk (PlanApplier). Per file backups are taken at confirm, after the hash check, with the list returned and restore steps. A write failure on the second file is reported as outcome unknown with the changed list.
- [ ] Refuse when any planned file resolves outside root. Dirty check across every planned file.
- [ ] Batch, wholeWordOnly false and replaceInComments true are refused before any launch. A .cs rename with no router or applier is refused, with no fall-through to text.
- [ ] Toolset path: drop the ToolsetFileEditMapper bullet (it has no production caller); test the real file_edit call on a locked VS toolset, which routes to the new rename.
- [ ] Tests: planHash mismatch; dirty referencing file; planned file outside root; backups created and listed; listed files unchanged after apply; partial failure reports unknown; write failure on file 2; refused before launch for batch, wholeWordOnly, replaceInComments; explicit ide or instancePid beats the preference; save called for changed VS documents only; dryRun returns the file list; confirm sends one confirm true; .vb and .fs refused with no bridge call; oldName not found; confirm on another action is ignored with a message; the precedence table; keyword newName.
- [ ] Submodule steps as in unit 3. Lite gate and FileEditHelper and MCP Core tests green. Commit, push, merge into wip.

### Unit 7: Generate flow for code_work and file_edit
Status: pending
Depends: 1, 6

- [ ] Write as given (decided): when the caller supplies newText or content for a .cs, .fs or .py file, it is written exactly as given. Generation runs only when no code is supplied.
- [ ] CodeWork is on by default (decided by the user): generation runs when no code is supplied. A setting turns it off; with it off, file_edit does not generate and tells the caller that generation needs CodeWork turned on, and asks the user whether to turn it on (decided: ask, do not turn it on silently).
- [ ] Generated code goes back to the calling AI for confirm. The caller may change it; the change is written without a second confirm. An empty returned string is refused, not written; the handoff case with no content is stated and tested.
- [ ] Fix CodeWorkConfirm (draft.Content ?? content drops the caller's edits): prefer the returned content. Assert the altered bytes land on disk.
- [ ] Specify in this unit before coding: the file_edit action or parameters, token storage and expiry, the model type, and the write path per type (.cs and .fs through the IDE, .py direct, with the type named in the reply). CodeWorkConfirm requires an existing non-empty file; file_edit create does not, and the test covers one of each.
- [ ] At generation store the file's sha256 in a new CodeWorkDraft field; refuse on mismatch at confirm. Drafts saved without a hash: ask the user before any compatibility code.
- [ ] Detection produces altered true in the reply; assert it.
- [ ] Tests: a normal .cs apply with exact text never calls the model; CodeWork on by default, so generation runs when no code is supplied; with it turned off the caller is asked to turn it on and nothing is generated; wrong or reused token; line-ending-only difference; handoff with no content; model failure writes nothing; unchanged and altered code; changed file refused; both tools use the shared flow.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 8: Method-scoped edit for .cs
Status: pending
Depends: 1, 2, 3, 5, 6, 7

- [ ] editAction method: parameters file, method, sha256 (required; missing is refused), optional selector, oldText, newText, confirm. Dry run and confirm both return the plan and write nothing; only confirm true writes.
- [ ] Accepted kinds: method, constructor, property and event accessors, operators, conversion operators, indexers, destructors, local functions. Refused: fields, types, events of the same name. Occurrence is not allowed in this mode.
- [ ] Use a new bridge action for the ranged replace; do not add arguments to replaceInFile (an older bridge would ignore them and edit the whole file). Send start and end line plus start and end column. The new action does its own newline normalization and backup, and is registered in the VS dispatch, the VS Code extension and docs/ide-bridge.md.
- [ ] Both bridges refuse a dirty file for plain apply, insert and delete too, not only method mode, with the expected reply shape. Tests in both bridges.
- [ ] The bridge checks sha256 of the disk bytes in the same call that writes. Test a change between dry run and confirm.
- [ ] Zero matches and several matches each get their own message and list their lines.
- [ ] Tests: edit lands only inside the method; two members on one line; expression-bodied; CRLF multi-line oldText; a match straddling the last line; stale sha256 refused; dirty file refused; non-.cs refused; dry run leaves the hash unchanged; same text inside and outside the method; confirm omitted writes nothing; each accepted kind and refused kind; ambiguous overloads without selector; partial method with two bodies; abstract or interface method with no body; file changed between dry run and confirm in each bridge; a backup is written.
- [ ] Submodule steps as in unit 3. Lite gate green. Commit, push, merge into wip.

### Unit 9: Markdown provider with heading-aware edits
Status: pending
Depends: 1, 2, 3, 6, 7, 8

- [ ] Decided now, before approval: use Markdig (a maintained parser), not a hand scanner. Check it with the dependency-selection skill first.
- [ ] Register the .md provider. file_read returns the heading outline (level, text, line, endLine) with the same payload shape, plus sha256.
- [ ] Actions and parameters: replace (keeps the heading line, covers its subsections); insert (appends at the end of the section); exact-text replace inside a section. Parameters: file, heading, sha256 (required), selector (line), oldText, newText, confirm. Dry run and confirm both return the plan and write nothing.
- [ ] Heading match: case-insensitive, inline markup stripped, leading # ignored; duplicate headings refused and listed unless a line selector is given.
- [ ] Tests: edit lands only in the section; a same heading in another section is untouched; nested headings; a heading inside a fenced code block is not a heading; ~~~ fences; indented code; HTML comments; YAML front matter is not a setext underline; ATX closing hashes; setext headings; CRLF file; LF input on a CRLF file; last section without a trailing newline; stale sha256 refused; missing heading refused; confirm omitted writes nothing; dry run leaves the hash unchanged.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 10: Docs and refusal wording
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7, 8, 9

- [ ] Re-read each file and check its statements by reading it: src/Common/src/Resources/mcp-tools.md (file_edit, file_read, the router, rename rule for .cs, method edit, markdown edits, preferred-IDE rule, confirm and planHash, generate flow, file_read row); docs/Host-MCP/file-edit-contract.md (row 20, lines 13, 25-33, 35, 44, 46-49); docs/Host-MCP/toolset-path-contract.md:33 (correct it to the real behaviour, since ToolsetFileEditMapper has no production caller); docs/self_test.md:74 and step 3; docs/features.md:18 and line 19 (preferredIde location); docs/ide-bridge.md:122; FileEditTools.cs [Description] (lines 17-42); code_work tool descriptions; PreferredIdeTools descriptions; comments in FileEditPlanner and IdeEditApplier that state the old launch and rename rules.
- [ ] Error strings and their resx files: IdeVsCodeLaunchUnsupported and IdeEditNotAnswering (now wrong) and PlanIdeKindUnsupported (FileEditHelper/src/Resources/Strings.resx). Tests assert the changed strings.
- [ ] CHANGELOG entry. Undo stays unverified until the live check confirms it.
- [ ] DocsMatchCodeTests passes. Lite gate green. Commit, push, merge into wip.

### Unit 11: Gate, install, live check, both IDEs
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10

- [ ] Lite gate green. Commit. Merge into local wip (no PR).
- [ ] Installers: the VS extension (scripts/update-vs-extension.ps1), the VS Code extension (scripts/update-vscode-extension.ps1), and the MCP server and bundled Roslyn helpers (name the install script). Save the previous packages to a named backup folder and write the rollback command before installing.
- [ ] Closing any IDE window or an AiDevHelpers.MCP process needs the person's yes in chat, and the other open sessions that use it are listed first. Prefer a separate scratch IDE instance.
- [ ] Set the preferred IDE with ide_set_preferred (not the legacy file, and not set_agent_preference, which sets context preferences). Assert which IDE handled each call from ide-diagnostics.log, or from the ide and pid added to the reply in unit 6.
- [ ] Scratch solution under F:\\scratch\\: its own git repo, two projects, a net48 project, a string-literal copy of the name, an unrelated same-named identifier, a repeated line inside and outside a method, a markdown file with duplicate headings. Its root is an approval root, so calls do not prompt unexpectedly.
- [ ] Cases: VS Code not open, launched by the call; both IDEs open on one solution; file_read with the outside-root prompt and refusal; the generate flow and CodeWork off; rename dry run (hashes unchanged, both files named), then apply (reference changed, string and unrelated identifier unchanged, repeated line untouched, solution builds); a method edit; an LF edit on a CRLF file; a markdown section edit; a .vb or .fs rename refused.
- [ ] Negative: dirty referencing file refused; stale hash refused after an external change; overload selection; local rename; rename with confirm omitted writes nothing; duplicate markdown heading refused.
- [ ] Recovery per route: test backup restore or git recovery for each route, and document only what passes.
- [ ] Check the expected text on disk in every changed file, with all documents saved.
- [ ] Record the reply in this plan. Correct the docs. Commit and merge into wip. If a case is blocked (a missing extension, workspace trust), mark the unit blocked, record the failure, and stop.
- [ ] Done when all of these pass.
