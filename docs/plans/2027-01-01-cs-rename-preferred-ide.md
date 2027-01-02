# .NET rename through the preferred IDE (depends on 2027-01-01-file-router-and-read)
State: draft
Change: Fold in the review and the person's decisions: the .claude\aidevhelpers.json fallback is migrated (verify, then remove, keep the old file); renaming a type also renames its matching .cs file in the same confirmed plan.

## Units

### Unit 1: findSymbol lookup engine and tests that parse real source
Status: pending

Status: pending

- [ ] Request: file, name, selector (line, column, containingType, kind), solution. Lines are 1-based; columns count UTF-16 code units (a tab is one column, a surrogate pair is two). The line-only or column-only selector matches the identifier whose range contains that position.
- [ ] Selector matching: containingType simple or qualified, nested types, generic arity, namespace clashes. Kinds: method, constructor, property, event, field, enum member, parameter, local, local const, local function, lambda, type parameter, record positional parameter, foreach, catch, out var, pattern, query variable, tuple element, explicit interface implementation, destructor, operator, indexer, primary constructor; top-level statements. Two same-named types in different namespaces are distinguished.
- [ ] Result: declarations[] with file, kind, containing type, name, line and column of the identifier, startLine, endLine, startColumn, endColumn. The range starts at the first doc comment or attribute (both orders) and ends at the declaration's last token.
- [ ] Multi-target and linked files: each compilation is searched; results merge by file and range; a declaration active only in the non-default target is found.
- [ ] Constructors are not separate matches for a type name. Partial types and partial methods are one symbol. Destructors and operators are matched by their keyword form.
- [ ] Not found and no-match return the candidate list or status, and each is paired with a positive match in the same source.
- [ ] Several declarations for one request refuse and return the candidates.
- [ ] Stub returns a wrong or empty result so tests fail on assertions.
- [ ] Cases through the shared Roslyn engine, net10 and net48: plain declaration; attributed with XML doc; Color Color; name in a comment or string before the identifier; foo vs Foo; class with one and two constructors; two same-named symbols; overloads; property; event; field; enum member; parameter; plain local; local const; record positional parameter; lambda parameter; local function; lambda; out var; pattern; foreach; catch; query variable; tuple element; type parameter; generic type; partial class and partial method; cross-file partial in declaration order; explicit interface implementation; @-escaped name; name inside an inactive #if; generated file; constructor-less type; multi-target project; a tab-indented line; a non-BMP character before the name; class, struct, interface, record, enum and delegate; multi-declarator field; expression-bodied member; all six range fields.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 2: findSymbol in both IDE bridges
Status: pending

Status: pending

- [ ] Put the lookup in the shared Engines project. Register it in RoslynHelper.Shared and in the VS IdeActions.cs dispatch (external/IdeHelpers), off the UI thread in TryInvokeAsync, with tests for each.
- [ ] Route: IdeInstanceRouter.CallAsync sends RoslynRouting.Actions to the helper when ide=VsCode. Add findSymbol to RoslynRouting.Actions, ROSLYN_ACTIONS and conformance/roslyn-actions.json, with its roslynClient test. Test the IdeInstanceRouter path. Add the docs/ide-bridge.md entry here.
- [ ] Hash: findSymbol returns the hash of the file bytes it parsed (BOM, encoding and newlines included); tests cover BOM, UTF-16 and CRLF files.
- [ ] Refresh: VS Code reloads document text and the file list before lookup. VS decision: when the workspace text differs from disk, the lookup waits a bounded time for the workspace to refresh, then refuses. Tests: added file; deleted file; changed csproj; changed referenced project or Directory.Build.props; newly added project; edit-on-disk-then-lookup in both IDEs.
- [ ] Reload failure (broken csproj) refuses instead of using the cache. A findSymbol on a deleted file refuses. A findSymbol timeout refuses.
- [ ] An older installed bridge without findSymbol refuses clearly.
- [ ] Dirty check: dirtyDocuments (VS: IdeActions.Documents.cs DirtyDocuments; VS Code: its dirty list) lists every dirty path, including buffers over 2,000,000 characters. Paths are normalized (case, links) before the check against the planned files; a case-differing path and a linked path are tested. A failed or timed-out dirtyDocuments refuses; a closed IDE refuses.
- [ ] Real-IDE check: install from wip, then one findSymbol run in VS and in VS Code.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 3: Preferred IDE, precedence, and launch
Status: pending

Status: pending

- [ ] Preferred IDE: RepoConfig.PreferredIde holds a solution path. Add a folder-based read for RepoPreferredIde, ProjectTools and PackageUpdateCoordinator, which hold only the repo root. The IDE (VS or VS Code) is derived from the configured value. Test the .sln at the root and in a subfolder; if the configured solution is missing or is not the one holding the file, refuse. Update PreferredIdeTools descriptions.
- [ ] Migration, then removal (decided): migrate the legacy preferredIde from .claude\aidevhelpers.json as data into the current config; verify the migrated value; then remove the fallback. The old file is kept.
- [ ] OutputService stays on .claude (outputChannels is not moved).
- [ ] Precedence, each row tested: explicit ide or instancePid wins (a pid resolves to its ide and solution first); ide and instancePid that disagree refuse; a dead pid refuses; else the preferred IDE, launched if it has not opened the solution; two preferred-IDE instances with the solution open refuse; an explicit ide with no instance running refuses; one open IDE without the solution when a preference exists refuses; else the only open IDE, if it holds the solution; else two open with no preference refuse; else none open, launch the preferred IDE (or refuse when none is set).
- [ ] Launch phases: a dry run never launches an IDE; launch happens only at confirm, for apply, insert, delete and create. State the change from today's launch and list the existing tests that change.
- [ ] Change IIdeEditRouter.Resolve and IdeEditRouter.Decide to take ide and pid, and pass them to every CallRawAsync (replaceInFile, newSolution, addProjectItem, build, diagnostics, findSymbol). A fake test asserts ide and pid on each action. Name the FileEditHelper-side interface that calls findSymbol and parses its reply (IFindSymbolClient, returning declarations[] and the text hash).
- [ ] IdeEditApplier.LaunchAsync: replace the IdeVsCodeLaunchUnsupported branch with the VS Code launch: find it, start it on the folder, wait for the bridge and the Roslyn helper, handle a missing extension, workspace trust, and timeout. A launched window is left open after a timeout and reported.
- [ ] Tests: each precedence row; VS Code launch not installed, missing extension, untrusted workspace, timeout, already-running window, success; both files present and differing; folder-based read for a subfolder .sln in ProjectTools and PackageUpdateCoordinator; migration then removal with the old file kept; a pid on a VS Code window resolves before the bridge sees it.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 4: Rename confirm, planHash, compile check, writes, and backups
Status: pending

Status: pending

- [ ] file_edit tool, FileEditRequest and EditResult gain confirm, ide, instancePid, planHash, selector (line, column, containingType, kind), and serialize planned, symbol, files, planHash, ide, pid.
- [ ] Dry run, or confirm not true, returns the plan and writes nothing. Only confirm true writes. confirm applies to this rename only; on other actions it is ignored with a message.
- [ ] Rename of a type also renames its matching .cs file (decided): the file rename is part of the same confirmed plan, listed in planned and covered by planHash.
- [ ] planHash covers the sorted planned files with each file's bytes, plus oldName, newName, selector and solution. Confirm recomputes and refuses on mismatch.
- [ ] The apply's changed set must equal the hashed set before any write; a new referencing file refuses.
- [ ] newName: validate the identifier; refuse keywords, @-escaped and equal-to-oldName names. Conflicts: a Roslyn check in the same scope (overload, shadowing local, member clash).
- [ ] Compile check: diagnostics on the in-memory renamed solution, across referencing projects and all target frameworks, before apply. Baseline is matched per individual diagnostic, mapped through the rename; a pre-existing error on a renamed line is not new. Any new error refuses and writes nothing.
- [ ] renameSymbol takes the per-file hashes as arguments (VS bridge, VS Code helper, protocol.md, fixtures). The bridge verifies them in the apply call; a bridge that does not confirm the hash check is refused.
- [ ] Writes: backups taken at confirm, after the hash check, and listed; refuse before writing if any backup fails or any file is read-only or locked; write by temp file and replace; encoding, BOM and line endings survive the VS Code write and the VS save. VS saves only changed documents after TryApplyChanges, then verifies. A failure on file 2 reports unknown with the changed list; restoring from the listed backups gives the original bytes. Open buffers are reloaded.
- [ ] VS failure paths defined and tested: TryApplyChanges false; save fails after apply; verify mismatch.
- [ ] Generated files (*.g.cs, designer files, obj) are refused explicitly.
- [ ] Refuse when any planned file resolves outside root. Dirty check across every planned file.
- [ ] Batch, wholeWordOnly false and replaceInComments true are refused before any launch. A .cs rename with no router or applier is refused, with no fall-through to text. PatchEngine callers that build a RenameOperation cannot send confirm or planHash, so a .cs rename from them is refused.
- [ ] Tests: planHash mismatch; a changed selector, newName or solution changes planHash; dirty referencing file; planned file outside root; backups created and equal to the original; planned files contain the new name and unlisted files are byte-identical; partial failure reports unknown; write failure on file 2; batch, wholeWordOnly, replaceInComments refused before launch; explicit ide or instancePid beats the preference; save called for changed VS documents only; dry run returns the file list and writes nothing; the exact call sequence for confirm; a newly added compile error writes nothing (bytes unchanged) in both engines; an error only in an unchanged dependent project or second target refuses; .vb, .fs and generated files refused with no bridge call; oldName not found; confirm on another action ignored with a message; second confirm of a used plan refused; keyword newName; newName equal to oldName; linked and multi-target files listed once; a swap of one error for another with the same id refuses; more than one declaration refuses with candidates; backup failure; each conflict type (overload, shadowing local, member clash); @ and invalid identifiers; .cs rename with no router; findSymbol returning several declarations refused; type rename renames the .cs file in the same plan.
- [ ] Lite gate and FileEditHelper and MCP Core tests green. Commit, push, merge into wip.
