# Method-scoped .cs edit and markdown section edits (depends on the router and rename plans)
State: draft
Change: Fold in the review and the person's decisions: a compile failure after a confirmed edit restores the file automatically; Replace section may rename the heading to one replacement heading at the original level.

## Units

### Unit 1: replaceRange bridge action in both IDEs
Status: pending

Status: pending

- [ ] Name it replaceRange. Arguments: filePath, sha256, startLine, startColumn, endLine, endColumn, oldText, newText, confirm. Reply: ok, planned, matches, changedLines, and the hash of the text it parsed.
- [ ] Coordinates: 1-based lines and columns; the end is inclusive; columns count UTF-16 code units (a tab is one column; a surrogate pair is two). State this in protocol.md; add shared fixtures both bridges must pass.
- [ ] sha256 is the hash of the file's bytes on disk (BOM, encoding and newlines included). Both bridges and the server use that one definition; a cross-bridge fixture with BOM, CRLF and UTF-16 checks it.
- [ ] occurrence is not an argument. Unknown arguments are ignored, so any occurrence value is refused with a clear message.
- [ ] Refusals, each tested: zero matches in range; several matches (return the match count); empty oldText; an invalid or out-of-file range; confirm false or omitted writes nothing and returns planned.
- [ ] Hash checks: the caller's sha256 is checked before the edit and again immediately before the write, under the bridge's file lock or an atomic swap; a test hook changes the file between the two checks and the write is refused.
- [ ] Backup: written before the write; the test asserts byte equality with the original. Location, naming, retention and restore steps are stated in docs.
- [ ] Dirty refusal applies to apply, insert and delete as well; the reply shape is defined and tested through IdeEditApplier.Interpret; the buffer and disk are unchanged on refusal.
- [ ] Add replaceRange to conformance/protocol.md and the fixtures, the VS dispatch (IdeActions.cs), the VS Code extension and docs/ide-bridge.md.
- [ ] Older bridge: a fake that ignores unknown arguments; the server never falls back to replaceInFile.
- [ ] Tests: sha256 missing refused; the file changing between the checks refused; match straddling a range bound; BOM and UTF-16 kept; newText with LF into CRLF; CRLF oldText against an LF file; no trailing newline; identical text outside the range left untouched; file not open in the IDE; stale sha256 refused; both bridges.
- [ ] Real-IDE check: after merging to wip, a replaceRange run in VS and VS Code.
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 2: Method-scoped .cs edit
Status: pending

Status: pending

- [ ] Depends on the rename plan (findSymbol and the preferred-IDE route).
- [ ] editAction method with filePath, method, sha256 (required; missing refused), optional selector, oldText, newText, confirm. Dry run, or confirm not true, returns the plan and writes nothing; only confirm true writes.
- [ ] selector format: the method's containing type (qualified, nested, with generic arity), its name, and its parameter types, so overloads, partial parts, same-named members in nested types, explicit interface implementations and static versus instance constructors are separated. Ambiguity returns the candidates and refuses.
- [ ] Naming in method: a method, a property getter or setter (Name.get, Name.set), an event add or remove, an operator, a conversion operator, an indexer, a destructor, a local function. Events of the same name are refused where they are not the named accessor. Auto-accessors with no body, expression-bodied properties and primary constructors are covered by a table in the docs and tests.
- [ ] Editable range: the method body from its signature's opening brace through its close; attributes, XML doc comments and the signature are outside the range and refused. Tests edit at the range edges.
- [ ] findSymbol and replaceRange run on one IDE instance, pinned by instancePid; an instance without findSymbol or the hash refuses clearly, and a test covers it.
- [ ] findSymbol returns the hash of the bytes it parsed; the caller's sha256 must equal both that hash and the disk hash. A test where the caller's sha256 matches disk but the parsed hash differs is refused.
- [ ] Several matches of oldText inside one body are refused with the match count (occurrence is banned in this mode).
- [ ] Compile report runs after the write. If it fails, the file is restored from the backup automatically and the reply says so (decided). When diagnostics are unavailable, the reply says "not verified"; errors that existed before the edit are not reported as new.
- [ ] Tests: edit lands only inside the method; two members on one line; expression-bodied; CRLF multi-line oldText; stale sha256 refused; dirty refused; non-.cs refused; dry run leaves the hash unchanged; dry run with confirm true; same text inside and outside (outside copy identical); confirm omitted writes nothing; each accepted and refused kind; ambiguous overloads without selector; partial method with two bodies; file changed between dry run and confirm; a broken body is restored after the compile report fails; backup equals the original; no diagnostics gives "not verified".
- [ ] Lite gate green. Commit, push, merge into wip.

### Unit 3: Markdown section edits
Status: pending

Status: pending

- [ ] Dependency: Markdig through Directory.Packages.props, checked with the dependency-selection skill first.
- [ ] Operations and parameters: Replace section (heading, sha256, newText, confirm) replaces the heading line and its subsections. Insert (heading, sha256, newText, confirm) appends at the end of the section after its subsections. Replace text in section (heading, sha256, oldText, newText, confirm) replaces exact text inside the section. A line selector picks one heading when titles repeat.
- [ ] A section operation without a heading is refused; only the legacy operation runs without one. Test that a section replace without a heading cannot overwrite the whole file.
- [ ] Replace section may rename the heading (decided): exactly one leading heading at the original level is allowed in newText; any other heading of the same or higher level is refused. newText without a heading is refused; an empty newText removes the section and is refused unless confirm is set.
- [ ] Section end: runs to the next heading of the same or higher level, counting only headings in the same container (quoted or list headings do not end a top-level section). Setext headings are two lines.
- [ ] After the edit, the whole document is re-parsed; the edit is refused if any heading outside the edited section changes (covers an unclosed fence or comment that swallows later headings, and a --- that turns the line above into a setext heading).
- [ ] Insert puts a blank line between the text and the next heading or the last line, and ends the file with a newline when it had one; exact bytes are asserted, including a file with no trailing newline.
- [ ] Several matches or zero matches of replace-text-in-section: refused with the count; the heading and subsections are in scope for the match.
- [ ] Outline: all headings with level, text, 1-based line and endLine. A ranged read or an over-cap file returns the outline without file content.
- [ ] Heading match: case-insensitive; inline markup stripped; leading # ignored. Duplicates are refused and listed unless a line selector is given.
- [ ] Write path: replaceRange or server-side, named in the docs; dirty refusal and the hash re-check run first; a dirty test is included.
- [ ] Tests: edit lands only in the section; duplicate refused and listed; line selector picks one; replace covers subsections; insert after subsections; outline lines and endLine; fenced code, ~~~ fences, indented code, HTML comments, front matter and headings in quotes or lists are not headings; ATX closing hashes; setext two-line replace; non-ASCII before a section; CRLF; LF input on CRLF; last section without trailing newline; BOM kept; backup written; heading rename allowed once; a second heading refused; a heading inside replacement text refused when it is not the single leading heading; a section replace without a heading refused; several matches; zero matches; dirty refused; stale sha256 refused; missing heading refused; confirm omitted writes nothing; dry run leaves the hash unchanged; re-parse catches a swallowed heading.
- [ ] Lite gate green. Commit, push, merge into wip.
