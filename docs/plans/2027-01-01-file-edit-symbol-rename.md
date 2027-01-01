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
Change: Fold in the third review and three answers: a rename that adds compile errors is refused (only errors over the baseline count); file_edit prompts for a root outside the approval roots; the whole code_work family is on by default. Also: PatchEngine routes through the router explicitly; providers claim only specific actions and fall back otherwise; the file_read gate changes are in the live filter and GateAsks; findSymbol's Core caller moves to unit 6 with precedence; launch moves to unit 6; newline matching uses an offset map; the method edit and markdown contracts are defined; the install and rollback steps are named.
Concurrency: 71fe28b10c2c

## Units

### Unit 1: File-type router at the service level
Status: pending
Depends: none

- [ ] Define IFileTypeHelper in FileEditHelper: Extensions, and for each action a CanHandle(action, parameters) check. A provider claims only the actions and parameters it runs (for example .md claims editAction section with heading); anything else falls back. Duplicate extension registration throws.
- [ ] Route at FileEditService.ExecuteAsync. PatchEngine (CodeWorkHelper/Patching/PatchEngine.cs:51) builds its own FileEditPlanner today: route it through the router explicitly and test it. fix_code and the code_work confirm path go through the same router.
- [ ] Create is FileEditPlanner.CreateAsync (reached from ExecuteAsync's create case). Rollback dispatches on targetFilePath; create dispatches on filePath. State both.
- [ ] No provider (or none claims the action): the current behaviour, via FileEditService and FileEditPlanner. FileEditPlanner.RequiresIde decides the IDE routing for .cs, .fs, .vb, .csproj, .fsproj, .vbproj, .props, .targets, .slnx, .sln, .xaml and .resx. A registered provider never bypasses IDE routing.
- [ ] Read fallback: a type with no read provider uses the text reader (defined here, used by unit 2).
- [ ] Tests: registry lists helpers; duplicate registration throws; case-insensitive extension pick; every legacy action on .md (apply, delete, rename, create, rollback) behaves as today; a .csproj and .vb edit with a router still goes through the applier; a file with no extension and a multi-dot name; PatchEngine, fix_code and code_work confirm go through the router; the reply fields asserted exactly.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 2: file_read and file_edit prompt for outside roots
Status: pending
Depends: 1

- [ ] file_read: FileReadTools (read-only), routed through the router. Register with .WithTools; add [ToolCategory], a reason, and BuiltInAllow like file_edit. The BuiltInAllow change affects only machines with no settings file (SeedIfMissing); existing users still get Claude Code's own prompt.
- [ ] Gate: change the inline filter in McpServiceCollectionExtensions (about line 317) and ApprovalScope.GateAsks / GateLooksAt, so a [SafeTool] read or write with a root outside the locked repo and approval roots prompts. Resolve links (junctions and symlinks) in the gate itself, not only in the tool. file_edit prompts the same way (decided).
- [ ] Trusted additionalDirectories do not prompt: state it in the docs. With no approval channel, an outside-root read is refused (stdio is removed from the server, so this covers the case that remains).
- [ ] Root: an omitted root gets the locked repo root (add file_read to FileEditLockedRoot.RootToInject). A passed root is not overwritten. An absolute or .. path outside root prompts or is refused.
- [ ] Docs rows for file_read in docs/ide-bridge.md and src/Common/src/Resources/mcp-tools.md are added in this unit, so DocsMatchCodeTests passes here.
- [ ] Reply JSON: path (full), encoding, bytes, sha256 of the whole file, lineEndings (LF, CRLF, mixed, none), lineCount (a trailing newline adds no line; an empty file is 0), range {startLine, endLine}, lines [{n, text}]. sha256 and lineCount describe the whole file when a range is given.
- [ ] Size cap: a stated number of serialized characters, set below the AgentFormatting.Fit budget, so a just-under reply arrives whole through the pipeline. Over the cap, refuse and name the range to ask for.
- [ ] BOM and encoding: extract the BOM helper from FileEditEngine.DetectEncoding (now private and not strict), add UTF-32 first (FF FE 00 00 is not UTF-16 LE), and use strict decoders. Refuse BOM-less Latin-1, lone CR and real binaries.
- [ ] Tests through the real pipeline: registration; outside-root prompt and refusal; a denied prompt reads nothing; a symlinked file and a junction pointing outside are prompted; an omitted root gets the locked root; a passed root is not overwritten; an absolute and a .. path; relative path resolution; startLine 0, past EOF, endLine before startLine, endLine past EOF, a single bound, missing file, directory; UTF-8 BOM; UTF-16 LE, BE; UTF-32; Latin-1 and BOM-less UTF-16 refused; a real binary refused; CRLF, mixed, none; empty file; no trailing newline; size just under and over the cap; sha256 equals the hash used by method and markdown edits.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 3: Newline normalization
Status: pending
Depends: 1, 2

- [ ] Matching: match over newline-normalized text with an offset map back to the file, so an LF oldText matches CRLF and LF regions alike, including with occurrence 0 in mixed files.
- [ ] Writing: convert newText or content to the ending of the matched region. A one-line oldText with a multi-line LF newText must not leave mixed endings in a CRLF file.
- [ ] Rule written now: mixed files use each matched region's own ending; a lone CR is kept as-is and never converted.
- [ ] Normalize batches in both bridges too (VS Code fileEdit.ts uses plain indexOf today), not only in the engine.
- [ ] occurrence and match counts match between the engine dry run and both bridges. Shared cases live in a data file that the engine tests and each bridge's own unit tests load; the conformance harness (protocol.md:105) answers with a refusal, so it cannot run them.
- [ ] Tests: LF on CRLF; CRLF on LF; mixed file occurrence 0 and N; insert before and after with LF content on CRLF; delete of a multi-line pattern; untouched lines byte-identical; one-line oldText with multi-line newText; lone CR; UTF-16 BE and a BOM kept in each bridge; dry run and apply counts equal.
- [ ] Submodule: same-named branch in external/IdeHelpers, commit, push the submodule first, merge it into its wip, then update the superproject pointer.
- [ ] Lite gate green. Its own commit, push, merge into wip.

### Unit 4: Lookup contract and tests that parse real source
Status: pending
Depends: none

- [ ] Request: file, name, selector, solution; output is 1-based line and column, matching renameSymbol.
- [ ] Selector fields: line, column, containingType, kind. Omitted with several matches, refuse and list each candidate.
- [ ] Result: declarations[] with file, kind, containing type, name (must equal the requested name), line and column of the identifier, startLine, endLine, startColumn and endColumn. Range start is the first doc comment or attribute; end is the declaration's last token.
- [ ] Constructors are not separate matches for a type name: a class with one or two constructors yields one candidate (the type). Partial types and partial methods are one symbol with several declarations.
- [ ] Stub returns a wrong or empty result, so the tests fail on assertions.
- [ ] Cases run against real source through the shared Roslyn engine, in net10 and net48: plain declaration; attributed with XML doc; Color Color; name in a comment or string before the identifier; foo vs Foo; class with one and two constructors; two distinct same-named symbols; overloads; property; event; field; enum member; parameter; plain local; local const; record positional parameter; lambda parameter; local function; lambda; out var; pattern; foreach; catch; query variable; tuple element; type parameter; generic type; partial class and partial method; cross-file partial, in declaration order; explicit interface implementation; @-escaped identifier and a name passed with @; name inside an inactive #if; generated file; a constructor-less type; a file in two projects, including a multi-target project (one match each time); name not found.
- [ ] Unsaved files are the router's job (unit 5); the engine never sees the buffer.
- [ ] Tests for the engine only. The Core caller and its ide assertions move to unit 6, where precedence lands.
- [ ] Merged with unit 5 as one commit: red then green, lite gate green.

### Unit 5: findSymbol in both IDEs
Status: pending
Depends: 1, 2, 3, 4

- [ ] Put the lookup in the shared Engines project. Register it in RoslynHelper.Shared and in the VS IdeActions.cs dispatch (external/IdeHelpers), off the UI thread in TryInvokeAsync, with tests for each.
- [ ] Route: IdeInstanceRouter.CallAsync sends RoslynRouting.Actions to the helper when ide=VsCode. Add findSymbol to RoslynRouting.Actions, ROSLYN_ACTIONS and conformance/roslyn-actions.json with its roslynClient test. Do not route through ideActions.ts (it does not use RoslynHelperClient); test the IdeInstanceRouter path.
- [ ] Add the findSymbol entry to docs/ide-bridge.md in this unit (DocsMatchCodeTests reads the action labels).
- [ ] Refresh: reload document text and the file list before findSymbol and renameSymbol (the VS Code helper caches MSBuildWorkspace). Tests: edit on disk then lookup; an added file; a deleted file; a changed csproj; a changed referenced project or Directory.Build.props; a newly added project; rename, external edit, rename keeps setCurrent consistent.
- [ ] Dirty check order: launch (unit 6), then dirty check, then lookup. dirtyDocuments lists every dirty path (text optional), not only buffers under 2,000,000 characters, in both IDEs. A dirtyDocuments call that fails or times out refuses. A dirty file outside the solution does not block. A closed IDE with no launch refuses the dirty check rather than passing it.
- [ ] Submodule steps as in unit 3. Lite gate green. Commit, push, merge into wip.

### Unit 6: Route .NET rename through the preferred IDE
Status: pending
Depends: 1, 2, 3, 4, 5

- [ ] Preferred IDE: RepoConfig.PreferredIde takes a solution path and uses its folder. Add a folder-based read for RepoPreferredIde, ProjectTools and PackageUpdateCoordinator (they hold only the repo root), and test both layouts: the .sln at the root and in a subfolder. Update PreferredIdeTools descriptions.
- [ ] Legacy .claude\\aidevhelpers.json: migrate its preferredIde into .aidevhelpers\\settings.json as data (not fallback code). Confirm with the person before coding the migration, since the repo rule asks before backwards-compatible code.
- [ ] OutputService stays out of scope: its outputChannels data is not moved, and a channel API is not added here.
- [ ] Precedence table, each row tested: explicit ide or instancePid wins (resolve a pid to its ide and solution first, so a VS Code window is never sent to the bridge with ide null); else the preferred IDE (launched if it has not opened the solution); else the only open IDE; else two open with no preference is refused; else none open: refuse, launch nothing.
- [ ] Change IIdeEditRouter.Resolve and IdeEditRouter.Decide to take ide and pid, and pass them to every CallRawAsync (replaceInFile, newSolution, addProjectItem, build, diagnostics, findSymbol). The FileEditHelper-side caller that calls findSymbol and parses the reply is named here and gets its ide from this rule. Helper routing passes ide=VsCode.
- [ ] IdeEditRouter finds only top-level solutions and refuses two of them; this limit stays, and rename takes no solutionPath parameter (stated in the docs).
- [ ] Launch VS Code when preferred and not open: find it, start it on the folder, wait for the bridge and the Roslyn helper, handle a missing extension, workspace trust and timeout.
- [ ] Add confirm, ide, instancePid, planHash to file_edit's tool, FileEditRequest and EditResult. Dry run, or a call with confirm not true, returns planned true, symbol, files, planHash, and writes nothing; only confirm true writes. confirm applies to this rename only; on every other action it is ignored with a message.
- [ ] planHash covers the sorted list of planned files with each file's bytes, plus oldName, newName, selector and solution. Confirm recomputes the file set and refuses on mismatch. A changed selector, newName or solution changes the hash.
- [ ] Compile errors: compute diagnostics on the in-memory renamed solution in both engines, before apply. Count only errors the rename adds over the baseline. If it adds any, refuse and write nothing (decided).
- [ ] newName: validate the identifier; refuse keywords, @-escaped and equal-to-oldName names. Existing name means a Roslyn conflict check in the same scope; tests for an overload, a shadowing local and a member clash.
- [ ] Writes: PlanApplier loops File.WriteAllText without handling, so change it to report per file, and change the VS save path too. VS saves only the changed documents after TryApplyChanges, then verifies. VS Code writes straight to disk. A write failure on file 2 is reported as outcome unknown with the changed list.
- [ ] Backups: Core takes them at confirm, after the hash check, and returns the per-file list with restore steps. The bridge verifies the per-file hashes in the apply call.
- [ ] Refuse when any planned file resolves outside root. Dirty check across every planned file.
- [ ] Batch, wholeWordOnly false and replaceInComments true are refused before any launch. A .cs rename with no router or applier is refused, with no fall-through to text.
- [ ] Toolset path: ToolsetFileEditMapper has no production caller, so test the real file_edit call on a locked VS toolset instead.
- [ ] Tests: planHash mismatch; dirty referencing file; planned file outside root; backups created and listed; listed files unchanged after apply; partial failure reports unknown; write failure on file 2; batch, wholeWordOnly, replaceInComments refused before launch; explicit ide or instancePid beats the preference; save called for changed VS documents only; dryRun returns the file list; confirm sends one confirm true and no later save or hash check is skipped; .vb and .fs refused with no bridge call; oldName not found; confirm on another action ignored with a message; a second confirm of a used plan refused; the precedence table; VS Code launch success and failure; ide passed on every IdeEditApplier call including compile report and create; linked and multi-target files listed once; keyword newName; newName equal to oldName.
- [ ] Submodule steps as in unit 3. Lite gate and FileEditHelper and MCP Core tests green. Commit, push, merge into wip.

### Unit 7: Generate flow for code_work and file_edit
Status: pending
Depends: 1, 2, 3, 4, 5, 6

- [ ] Defined before coding: file_edit gets an instruction field (the input that drives generation; no instruction field exists today). Token storage: in memory, with expiry 15 minutes. Model type: the local CodeWork model. Write path: .cs and .fs through the IDE, .py direct, named in the reply.
- [ ] Trigger: generation runs only when newText and content are both null (not empty). newText of "" is a deletion and never generates.
- [ ] Default: the whole code_work family is on by default (decided). SettingKeys.Defaults and SettingsResolverTests (line 57) change; the code_work start, execute and confirm tools follow the same setting. Update the docs.
- [ ] When off: the reply says generation needs CodeWork on and names where to turn it on (the global tray toggle, read once when options are configured), and whether a restart is needed. Nothing is generated.
- [ ] Confirm: the confirm call writes the content it carries; no further confirm. Fix CodeWorkConfirm (draft.Content ?? content drops the caller's edits) so the carried content wins. An empty returned string is refused, not written.
- [ ] Altered detection: compare the returned content with the generated content after normalizing line endings. A line-ending-only difference gives altered false; a real change gives altered true in the reply.
- [ ] At generation store the file's sha256 in a new CodeWorkDraft field; refuse on mismatch at confirm. A draft saved without a hash: ask the person before adding compatibility code.
- [ ] A failed write keeps the draft and token.
- [ ] Tests: newText null triggers, "" does not; default on and off; the off reply; wrong or reused token; token expiry; line-ending-only difference is not altered; real change is altered; caller content beats draft.Content on disk for code_work; hashless old draft; .fs and .py write paths; a failed write keeps draft and token; a setting turned off blocks confirm of an existing draft; changed file refused.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 8: Method-scoped edit for .cs
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7

- [ ] editAction method: parameters file, method, sha256 (required; missing is refused), optional selector, oldText, newText, confirm. Dry run, or a call with confirm not true, returns the plan and writes nothing; only confirm true writes.
- [ ] Accepted kinds: method, constructor, property and event accessors, operators, conversion operators, indexers, destructors, local functions. Refused: fields, types, events of the same name. Occurrence is not allowed in this mode.
- [ ] Selection: several bodies (partial method) need a selector; a selector that names the wrong file is refused.
- [ ] A match crossing either bound of the method's range is refused.
- [ ] Check the caller's sha256 before and after findSymbol, because findSymbol reads the IDE workspace while the hash covers disk bytes; a change between them is refused.
- [ ] New bridge action named replaceRange (or similar), with its reply shape stated. It is added to conformance/protocol.md and the fixtures, and an older bridge that answers unknown action gives a refusal with a clear message. Do not add arguments to replaceInFile. The action does its own newline normalization and backup, and is registered in the VS dispatch, the VS Code extension and docs/ide-bridge.md.
- [ ] The compile report does not run for a method edit; stated and tested.
- [ ] Both bridges refuse a dirty file for plain apply, insert and delete too, with the expected reply shape. First check the current replaceInFile reply and that it stays compatible with IdeEditApplier.Interpret.
- [ ] The bridge checks sha256 of the disk bytes in the same call that writes.
- [ ] Zero matches and several matches each get their own message and list their lines.
- [ ] Tests: edit lands only inside the method; two members on one line; expression-bodied; CRLF multi-line oldText; a match straddling the last line and the first line or start column; BOM and UTF-16 kept; lower and upper case sha256; newText with LF into CRLF; stale sha256 refused; dirty file refused; non-.cs refused; dry run leaves the hash unchanged; same text inside and outside the method (the outside copy identical before and after); confirm omitted writes nothing; each accepted and refused kind; ambiguous overloads without selector; partial method with two bodies; abstract or interface method with no body; file changed between dry run and confirm in each bridge; wrong file in selector; VS Code preferred routing; write failure leaves the file and backup; a backup is written.
- [ ] Submodule steps as in unit 3. Lite gate green. Commit, push, merge into wip.

### Unit 9: Markdown provider with heading-aware edits
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7, 8

- [ ] Dependency: Markdig, added through Directory.Packages.props. Check it with the dependency-selection skill before adding it.
- [ ] Actions: editAction section, with heading, sha256 (required), optional selector (line), oldText, newText, confirm. Replace keeps the heading line and covers its subsections. Insert appends at the end of the section, after subsections. Exact-text replace inside a section uses the existing apply when no heading is given. Dry run, or confirm not true, returns the plan and writes nothing.
- [ ] Section end: a section runs until the next heading of the same or higher level. Setext headings (two lines) are handled.
- [ ] Parser: Markdig with the YAML front matter extension. The outline lists all headings, including those in lists and block quotes, as 1-based lines with level, text, line and endLine.
- [ ] Heading match: case-insensitive, inline markup stripped, leading # ignored. Duplicate headings are refused and listed unless a line selector is given; a wrong line selector is refused.
- [ ] file_read returns the outline with the shared payload shape and sha256.
- [ ] Tests: edit lands only in the section; a duplicate heading refused and listed; a line selector picking one; a wrong line refused; replace covering subsections; insert after subsections; outline lines and endLine; headings in fenced code blocks, ~~~ fences, indented code, HTML comments and YAML front matter are not headings; ATX closing hashes; setext headings; CRLF file; LF input on CRLF; last section without trailing newline; BOM kept; backup written; several matches inside one section; a .md edit without a heading still works through the legacy path; stale sha256 refused; missing heading refused; confirm omitted writes nothing; dry run leaves the hash unchanged.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 10: Docs and refusal wording
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7, 8, 9

- [ ] Re-read each file and check its statements by reading it: src/Common/src/Resources/mcp-tools.md (mcp-tools.md:91 preferred-IDE location); docs/Host-MCP/file-edit-contract.md (row 20, lines 13, 25-33, 35, 44, 46-49); docs/Host-MCP/toolset-path-contract.md:33 (correct to the real behaviour, since ToolsetFileEditMapper has no production caller); docs/self_test.md:74 and step 3; src/Common/src/Resources/mcp-self-test.md if its stdio step is affected; docs/features.md:18 and line 19 (preferredIde location); docs/ide-bridge.md:126 and :122; conformance/protocol.md (findSymbol, the ranged replace, dirtyDocuments); FileEditHelper/src/SelfTest.md; FileEditTools.cs [Description] (lines 17-42); code_work tool descriptions; PreferredIdeTools descriptions; the CodeWork default; comments in FileEditPlanner and IdeEditApplier that state the old launch and rename rules.
- [ ] Error strings: IdeEditNotAnswering (Strings.resx:598) says Visual Studio and IdeInstanceRouter says "No open Visual Studio instance" for either IDE; both are reworded. IdeVsCodeLaunchUnsupported is removed. PlanIdeKindUnsupported lives in FileEditHelper/src/Resources/Strings.resx. Tests assert the literal phrases, not only the resource key.
- [ ] CHANGELOG entry. Undo stays unverified until the live check confirms it.
- [ ] Each unit adds its own docs rows; this unit is the final check.
- [ ] DocsMatchCodeTests passes. Lite gate green. Commit, push, merge into wip.

### Unit 11: Gate, install, live check, both IDEs
Status: pending
Depends: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10

- [ ] Installers: the VS extension (scripts/update-vs-extension.ps1), the VS Code extension (scripts/update-vscode-extension.ps1), and the MCP server and bundled Roslyn helpers (the install script is named when the unit starts). Elevated installs need a UAC step, with the person's yes.
- [ ] Before installing: save the previous packages to a named backup folder; write the exact restore commands into this plan.
- [ ] Closing any IDE window or an AiDevHelpers.MCP process needs the person's yes in chat, and the other open sessions that use it are listed first. Prefer a separate scratch IDE instance.
- [ ] Scratch root: add it as an approval root only with the person's yes, and remove it afterwards.
- [ ] Set the preferred IDE with ide_set_preferred. Assert which IDE handled each call from ide-diagnostics.log, or from the ide and pid added to the reply in unit 6 (unit 6 adds them).
- [ ] Scratch solution under F:\\scratch\\: its own git repo, two projects, a net48 project, a string-literal copy of the name, an unrelated same-named identifier, a repeated line inside and outside a method, a markdown file with duplicate headings.
- [ ] Cases: VS Code not open, launched by the call; both IDEs open on one solution; VS preferred but closed; file_read with the outside-root prompt and refusal; file_edit with the outside-root prompt; the generate flow with CodeWork on and off; file_edit create; code_work confirm with altered content; rename dry run (hashes unchanged, both files named), then apply (reference changed, string and unrelated identifier unchanged, repeated line untouched, solution builds); a compile-error rename refused; a method edit; an LF edit on a CRLF file; a markdown section edit; a non-.NET fallback file; a .vb or .fs rename refused; VS Code launch blocked or extension missing; rollback of a backup.
- [ ] Negative: dirty referencing file refused; stale hash refused after an external change; overload selection; local rename; rename with confirm omitted writes nothing; duplicate markdown heading refused.
- [ ] Check the expected text on disk in every changed file, with all documents saved.
- [ ] Record the reply in this plan (the live-run reply, named). Correct the docs. Commit, merge into wip, and push wip when the plan is done (the project memory says so). If a case is blocked, mark the unit blocked, record the failure, and stop.
- [ ] Done when all of these pass.
