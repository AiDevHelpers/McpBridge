# .NET rename through the preferred IDE (depends on 2027-01-01-file-router-and-read)
State: draft

## Units

### Unit 1: findSymbol lookup engine and tests that parse real source
Status: pending
Review: model=sonnet prompt=51c337019af2
[high] "unit 8 accepts them" names a unit that does not exist; "the rest listed in the unit" has no list -- write the full kind list and say which unit accepts destructors and operators. [high] Multi-target and linked files give one match each time, but #if branches differ per target -- say which compilations are searched, how results merge, and test a declaration active only in the non-default target. [medium] Line and column units are undefined (UTF-16 offset, tabs, surrogate pairs), and line-only or column-only selectors do not say whether they match the identifier or the whole range -- define both and test a tab-indented line and a non-BMP character before the name. [medium] "name not found" and "selector matches nothing" would pass against an empty stub -- assert the candidate list or status, and pair each with a positive match in the same source. [medium] Missing cases: containingType qualified, nested, generic arity, namespace clash; class, struct, interface, record, enum, delegate; destructor, operator, indexer; primary constructor; top-level statements. [medium] Range tests are not required -- assert all six line/column fields for a doc comment plus attribute (both orders), a multi-declarator field and an expression-bodied member. [low] "Merged with unit 2 as one commit" conflicts with unit 2's own commit line and the repeated gate line -- state one commit point.

- [ ] Define the request: file, name, selector (line, column, containingType, kind), solution. Output is 1-based line and column, matching renameSymbol.
- [ ] Selector matching: containingType simple or qualified, nested types, generic arity, namespace clashes; kind from a listed set (method, constructor, property, event, field, enum member, parameter, local, local function, lambda, type parameter, and the rest listed in the unit). Two same-named types in different namespaces are distinguished.
- [ ] Result: declarations[] with file, kind, containing type, name (equal to the requested name), line and column of the identifier, startLine, endLine, startColumn, endColumn. Range start is the first doc comment or attribute; end is the declaration's last token.
- [ ] Constructors are not separate matches for a type name. Partial types and partial methods are one symbol. Destructors and operators are matched by their keyword form (unit 8 accepts them).
- [ ] Stub returns a wrong or empty result so tests fail on assertions.
- [ ] Cases through the shared Roslyn engine, net10 and net48: plain declaration; attributed with XML doc; Color Color; name in a comment or string before the identifier; foo vs Foo; class with one and two constructors; two same-named symbols; overloads; property; event; field; enum member; parameter; plain local; local const; record positional parameter; lambda parameter; local function; lambda; out var; pattern; foreach; catch; query variable; tuple element; type parameter; generic type; partial class and partial method; cross-file partial in declaration order; explicit interface implementation; @-escaped name and a name passed with @; name inside an inactive #if; generated file; a constructor-less type; a file in two projects or a multi-target project (one match each time); selector by line only, column only, containingType, kind; a selector that matches nothing; the candidate list contents; name not found.
- [ ] Merged with unit 2 as one commit: red then green, lite gate green. Submodule steps as in the router plan.
- [ ] Lite gate green.

### Unit 2: findSymbol in both IDE bridges
Status: pending
Review: model=sonnet prompt=ce1d0f632d72
[high] findSymbol's text hash is compared with the caller's sha256; a BOM, non-UTF-8 encoding, or an unsaved VS buffer makes them differ -- define the hash over file bytes (or one exact decoding) and test BOM, UTF-16 and CRLF files. [medium] VS refresh is left as "state how" -- decide now (refuse or wait when workspace text differs from disk), with a bounded wait. [medium] "rename, external edit, rename keeps setCurrent consistent" needs unit 4's rename path -- test today's renameSymbol here or move it to unit 4. [medium] Missing tests: older bridge without findSymbol refuses clearly; findSymbol timeout; reload failure (broken csproj) refuses instead of using the cache; findSymbol on a deleted file. [medium] "Every planned file is checked, the planned-file check governs" is ambiguous and no plan exists in this unit -- say which path list is compared with dirtyDocuments, how paths normalize (case, links), and test case-differing and linked paths. [low] No real-IDE check listed -- add an install from wip and one findSymbol run in VS and VS Code.

- [ ] Put the lookup in the shared Engines project. Register it in RoslynHelper.Shared and in the VS IdeActions.cs dispatch (external/IdeHelpers), off the UI thread in TryInvokeAsync, with tests for each.
- [ ] Route: IdeInstanceRouter.CallAsync sends RoslynRouting.Actions to the helper when ide=VsCode. Add findSymbol to RoslynRouting.Actions, ROSLYN_ACTIONS and conformance/roslyn-actions.json, with its roslynClient test. Test the IdeInstanceRouter path. Add the docs/ide-bridge.md entry here.
- [ ] Refresh: reload document text and the file list before lookup in the VS Code helper (it caches MSBuildWorkspace). For VS, state how its workspace refreshes and test edit-on-disk-then-lookup in both. Tests: an added file; a deleted file; a changed csproj; a changed referenced project or Directory.Build.props; a newly added project; rename, external edit, rename keeps setCurrent consistent.
- [ ] findSymbol returns the hash of the text it parsed; the caller requires it to equal its sha256.
- [ ] Dirty check: dirtyDocuments (VS: IdeActions.Documents.cs DirtyDocuments; VS Code: its dirty list) lists every dirty path, including buffers over 2,000,000 characters, in both IDEs. A dirtyDocuments call that fails or times out refuses. A closed IDE refuses the dirty check. Every planned file is checked, including linked files outside the solution folder; the planned-file check governs.
- [ ] Tests: dirtyDocuments failure and timeout refuse; a large dirty buffer is still listed, in both IDEs; a closed IDE refuses; the hash equality check.
- [ ] Submodule steps as in the router plan. Lite gate green. Commit, push, merge into wip.

### Unit 3: Preferred IDE, precedence, and launch
Status: pending

- [ ] Preferred IDE: RepoConfig.PreferredIde takes a solution path. Add a folder-based read for RepoPreferredIde, ProjectTools and PackageUpdateCoordinator, which hold only the repo root. Test the .sln at the root and in a subfolder. Update PreferredIdeTools descriptions.
- [ ] Open question for the person before coding: remove the .claude\\aidevhelpers.json fallback in RepoConfig, and migrate the legacy preferredIde as data. The repo rule asks before backwards-compatible code.
- [ ] OutputService stays on .claude (outputChannels is not moved).
- [ ] Precedence, each row tested: explicit ide or instancePid wins (a pid resolves to its ide and solution first); else the preferred IDE, launched if it has not opened the solution; else the only open IDE, and if it lacks the solution, refuse; else two open with no preference, refuse; else none open, launch the preferred IDE (or refuse when none is set). State the change to today's launch-at-confirm for apply, insert, delete and create, and list the existing tests that change.
- [ ] Change IIdeEditRouter.Resolve and IdeEditRouter.Decide to take ide and pid, and pass them to every CallRawAsync (replaceInFile, newSolution, addProjectItem, build, diagnostics, findSymbol). Name the FileEditHelper-side interface and method that calls findSymbol and parses its reply (the new IFindSymbolClient, returning declarations[] and the text hash).
- [ ] IdeEditApplier.LaunchAsync: replace the IdeVsCodeLaunchUnsupported branch here with the VS Code launch: find it, start it on the folder, wait for the bridge and the Roslyn helper, handle a missing extension, workspace trust and timeout.
- [ ] IdeEditRouter finds only top-level solutions and refuses two of them; this limit stays and is stated in the docs.
- [ ] Tests: each precedence row; both files present and differing; folder-based read for a subfolder .sln in ProjectTools and PackageUpdateCoordinator; VS Code launch success and failure; ide passed on every IdeEditApplier call including compile report and create; a pid on a VS Code window resolves before the bridge sees it.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 4: Rename confirm, planHash, compile check, writes, and backups
Status: pending

- [ ] file_edit tool, FileEditRequest and EditResult gain confirm, ide, instancePid, planHash, selector (line, column, containingType, kind), and serialize planned, symbol, files, planHash, ide, pid.
- [ ] Dry run, or confirm not true, returns the plan and writes nothing. Only confirm true writes. confirm applies to this rename only; on other actions it is ignored with a message.
- [ ] planHash covers the sorted planned files with each file's bytes, plus oldName, newName, selector and solution. Confirm recomputes and refuses on mismatch.
- [ ] newName: validate the identifier; refuse keywords, @-escaped and equal-to-oldName names. Conflicts: a Roslyn check in the same scope (overload, shadowing local, member clash).
- [ ] Compile errors: compute diagnostics on the in-memory renamed solution in both engines before apply. Over the baseline is counted per diagnostic id and file; a pre-existing error on a renamed line is not new. Any new error refuses and writes nothing.
- [ ] renameSymbol takes the per-file hashes as arguments (VS bridge, VS Code helper, protocol.md, fixtures). The bridge verifies them in the apply call. A bridge that does not confirm the check is refused.
- [ ] Writes: PlanApplier reports per file (today it loops File.WriteAllText with no handling), and the VS save path changes too. VS saves only changed documents after TryApplyChanges, then verifies. VS Code writes to disk. A write failure on file 2 is outcome unknown with the changed list; restore steps name the backup list, and open buffers are reloaded.
- [ ] Backups: Core takes them at confirm, after the hash check, and returns the per-file list.
- [ ] Refuse when any planned file resolves outside root. Dirty check across every planned file.
- [ ] Batch, wholeWordOnly false and replaceInComments true are refused before any launch. A .cs rename with no router or applier is refused, with no fall-through to text. PatchEngine callers that build a RenameOperation cannot send confirm or planHash, so a .cs rename from them is refused, tested.
- [ ] Tests: planHash mismatch; a changed selector, newName or solution changes planHash; dirty referencing file; planned file outside root; backups created and listed; listed files unchanged after apply; partial failure reports unknown; write failure on file 2; batch, wholeWordOnly, replaceInComments refused before launch; explicit ide or instancePid beats the preference; save called for changed VS documents only; dryRun returns the file list; confirm sends one confirm true and no later save or hash check is skipped; a newly added compile error writes nothing (bytes unchanged) in both engines; .vb and .fs refused with no bridge call; oldName not found; confirm on another action ignored with a message; second confirm of a used plan refused; keyword newName; newName equal to oldName; linked and multi-target files listed once.
- [ ] Lite gate and FileEditHelper and MCP Core tests green. Commit, push, merge into wip.
