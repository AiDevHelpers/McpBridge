# Staging root for the elevated install scripts
State: implementing
Change: User answers from review: existing root is refused, not repaired; Users get no access; the chat yes is enough for unsigned local binaries (no signature check); the source folder is a broker argument with a wildcard, and the content is checked after copy. Review findings folded in (pins, junctions, atomic create, explicit owner, no path parameter, stale-file clearing, Depends on 1).
Concurrency: 2fdba6ac2ed5
Branch: plan/staging-root
Worktree: F:\source\McpBridge-wt\plan-staging-root

## Units

### Unit 1: Staging root creator (elevated, pinned)
Status: pending
Review: model=sonnet prompt=083ca4c57ae0
[high] implement-2026-12-26-staging-root.md was not regenerated from the revised plan; regenerate before any unit starts. -- fix [high] DirectoryInfo.Create / CreateDirectory succeed silently on an existing folder; a user-created folder between check and create is accepted. Use CreateDirectoryW with security attributes and fail on ERROR_ALREADY_EXISTS, and re-read owner, exact DACL, reparse state and emptiness after create. Red test for "appeared between check and create". -- fix [medium] Assert the full descriptor: owner S-1-5-32-544, protected DACL, exactly two Allow ACEs (544 and 18), FullControl, CI|OI, no inherited ACEs. -- fix [medium] State the function-first pattern (as gate-tpm.ps1: functions, return when dot-sourced, then pin check, then elevation check); pin tests run on a temp copy so -WritePin never rewrites the repo pin. -- fix [medium] Real creation proof: a named elevated test, or a Unit 4 step reading the created root's owner and DACL from an elevated process. Pick one. -- fix [medium] Rerun or reinstall hits the refusal because the root exists: say create runs only when the root is absent, its refusal has a distinct exit code and message, and how a bad root is removed by hand. -- fix [low] Say the script has no path parameter at all; only dot-sourced functions take a path. -- fix [low] Red tests for the parent check: reparse parent, untrusted parent owner. -- fix QUESTION: ProgramData lets any user create folders, so a user process can pre-create AiDevHelpersStaging and block the install. Is removing it by hand with admin rights acceptable as the only fix? QUESTION: docs/plans/2026-12-26-service-install-staging-followup.md Unit 1 has the installer replace a bad existing staging folder, while this plan refuses it. Should both behaviours exist (installer repairs, this script refuses), or does one plan supersede the other?
Depends: none

Adds scripts/staging-root-create.ps1 and scripts/staging-root-create.sha256 (uppercase SHA-256, ascii). Creates %ProgramData%\AiDevHelpersStaging (path from [Environment]::GetFolderPath('CommonApplicationData'); no path parameter on the run path) atomically with its security descriptor: owner S-1-5-32-544, inheritance off with no inherited ACEs kept, FullControl for S-1-5-32-544 and S-1-5-18 only, ContainerInherit,ObjectInherit. Users get no access. Refuses an existing root: any existing folder, reparse point or non-directory is refused before any ACL is read or written. Parent check: parent owner trusted and not a reparse point (not the full trust rule; ProgramData grants Users create).
- [ ] Red: a pre-existing root (any kind) is refused; a junction or file at the path is refused; a root that fails the descriptor check is refused. Pure functions for the descriptor build and the judgement, tested in ScriptHelper tests against StagingFolderTrust.Refusal.
- [ ] Red: pin tests. -WritePin writes scripts/staging-root-create.sha256; a changed script fails the hash check with exit 4 before any other logic; the script has no Read-Host and no lib dot-sources.
- [ ] Green: implement; wrap the whole script in try/catch; hash check runs first, then the elevation check.
- [ ] Elevated-category test or Unit 4 covers real creation; unelevated tests do not create an Administrators-owned folder.
- [ ] Tests green in the worktree.

### Unit 2: Dev package staging (local build)
Status: pending
Review: model=sonnet prompt=d9505a94581f
[high] A wildcard -SourceFolder in the broker manifest plus approve-all lets any process running as the user call the broker with its own folder, with no prompt and no chat yes; with service-install also approved, that is unprompted LocalSystem code execution. Keep populate out of the broker manifest, or have the user accept this risk explicitly. -- user decision (QUESTION 1) [high] The root is checked only after the copy, but emptying it comes first. Before any delete, require the root to exist with the exact Unit 1 owner and DACL and not be a reparse point; never create it here; no destination parameter on the run path. Red test per refusal. -- fix [high] "The copy's content is checked by the broker's walk" is wrong: StagingFolderTrust.Walk checks owner, ACL and reparse points, never content. Remove the claim. -- fix [high] implement file still has dev-key trust and older wording; regenerate it. -- fix [medium] Source tree is user-writable: copy file by file, recheck each path (or open without following reparse points), compare the copied set with the checked set. -- fix [medium] Partial copy must empty the root, exit non-zero, and make Unit 4 stop unless populate exits 0. Red test. -- fix [medium] Put check, empty and copy in functions taking source and destination, tested on temp folders with an injected security judgement. -- fix [medium] Missing cases: nested or parent junction in source; relative -SourceFolder (require full path); source equal to or inside the staging root (refuse overlap). Test each. -- fix [low] List build-vs-extension-vsix.ps1 and the VS Code VSIX build as preconditions; say whether populate verifies Debug or only documents it. -- fix [low] The broker's wildcard does not match quotes or ( ) & ; $; note the limit (e.g. Program Files (x86) refused). -- fix [low] Repeat the try/catch, pin-check-first, elevation and exit-code skeleton, or say same as Unit 1. -- fix QUESTION: After approve-all, the broker runs populate with any source folder and no prompt, so the chat yes is not enforced. Accept that any process running as you could get LocalSystem, or should populate need its own UAC prompt each time?
Depends: 1

Depends: 1. Adds scripts/staging-root-populate.ps1 and scripts/staging-root-populate.sha256. Takes -SourceFolder (the broker argument, wildcard in the manifest; Unit 3). Precondition: a Debug build (build-package.ps1 -Configuration Debug). Steps: reject reparse points across the whole source tree, including its root and parents; require AiDevHelpers.Host.exe and AiDevHelpers.MCP.Http.exe; empty the staging root without following links (stale files removed); copy; then check the staging root's ACL and reparse state. No signature check: the chat yes is the trust for unsigned local binaries; the copy's content is checked by the broker's existing walk before service-install runs.
- [ ] Red: missing Host.exe refused; missing MCP.Http.exe refused; source junction refused; stale file in the root removed after populate.
- [ ] Red: pin tests as in Unit 1 for populate.
- [ ] Green: implement; the in-script check stays minimal (no C# walker loaded into pwsh).
- [ ] Tests green in the worktree.

### Unit 3: Manifest and approvals for the two staging scripts
Status: pending
Depends: 1, 2

Depends: 1 and 2. Adds both scripts to .aidevhelpers/elevated.json with exact args: staging-root-create takes none; staging-root-populate takes -SourceFolder with a wildcard value. Lists the two pin files under pins. Runs approve-all once after a chat yes.
- [ ] Test: each staging script entry has exact args and the pins list; the only wildcard is populate's -SourceFolder value.
- [ ] Run approve-all for the worktree with a chat yes and one UAC prompt.
- [ ] Tests green.

### Unit 4: Install from the staging root and record the follow-up
Status: pending
Depends: 1, 2, 3

Depends: 1, 2 and 3. Runs staging-root-create, then staging-root-populate -SourceFolder (the Debug package, verify-wip build from wip), then service-install.ps1 -SourceFolder %ProgramData%\AiDevHelpersStaging. Records the remaining follow-up (signed release packages, stage-package, uninstall) in docs/plans/2025-12-25-service-install-source-v2.md Unit 3.
- [ ] Each elevated step runs only after the user's yes in chat, with one UAC prompt each.
- [ ] Service install reports the entries Approved; the plan's Unit 3 follow-up is updated.
