# Staging root for the elevated install scripts
State: implementing
Change: User answers from review: existing root is refused, not repaired; Users get no access; the chat yes is enough for unsigned local binaries (no signature check); the source folder is a broker argument with a wildcard, and the content is checked after copy. Review findings folded in (pins, junctions, atomic create, explicit owner, no path parameter, stale-file clearing, Depends on 1).
Change: User decisions from the second review round: populate stays in the broker manifest with a wildcard -SourceFolder and the risk is accepted (any process running as the user can get LocalSystem through it); a bad root is repaired by the installer in docs/plans/2026-12-26-service-install-staging-followup.md Unit 1, not removed by hand; this create script refuses an existing root with its own exit code and message. Review findings folded in: atomic create, full descriptor assertions, root checked before any delete, file-by-file copy with recheck, overlap and relative-path refusals, failure empties the root and exits non-zero.
Branch: plan/staging-root
Worktree: F:\source\McpBridge-wt\plan-staging-root

## Units

### Unit 1: Staging root creator (elevated, pinned)
Status: pending

Adds scripts/staging-root-create.ps1 and scripts/staging-root-create.sha256 (uppercase SHA-256, ascii). No parameters on the run path. Path from [Environment]::GetFolderPath('CommonApplicationData'). Creates %ProgramData%\AiDevHelpersStaging only when it is absent, atomically with its security descriptor (CreateDirectoryW with SECURITY_ATTRIBUTES; fails on ERROR_ALREADY_EXISTS): owner S-1-5-32-544, protected DACL with exactly two Allow ACEs (S-1-5-32-544 and S-1-5-18), FullControl, ContainerInherit,ObjectInherit, no inherited ACEs, no Users access. After create, re-read owner, DACL, reparse state and emptiness; refuse on any mismatch. An existing root (any kind, reparse point or non-directory included) is refused with exit code 5 and a distinct message; the installer in docs/plans/2026-12-26-service-install-staging-followup.md Unit 1 repairs it. Parent check: parent owner trusted and not a reparse point (not the full trust rule). Structure: functions first; the script returns when dot-sourced; then the pin check (exit 4 on mismatch), then the elevation check; the whole script in try/catch; no Read-Host.
- [ ] Red: existing root of each kind refused with exit 5; a junction or file at the path refused; a folder appearing between check and create refused; a reparse parent and an untrusted parent owner refused (pure judgement functions, tested in ScriptHelper tests).
- [ ] Red: the descriptor builder output asserts owner, protected DACL, exactly two Allow ACEs, FullControl, CI|OI, no inherited ACEs.
- [ ] Red: pin tests on a temp copy (never the repo pin): -WritePin writes the pin; a changed script fails with exit 4 before any other logic.
- [ ] Real creation: a named elevated test, run once after a chat yes; it reads the created root's owner and DACL from the elevated process.
- [ ] Green: implement; tests green in the worktree.

### Unit 2: Dev package staging (local build)
Status: pending

Depends: 1. Adds scripts/staging-root-populate.ps1 and scripts/staging-root-populate.sha256. Takes -SourceFolder (a full path; the broker wildcard value; the broker's * does not match quotes or ( ) & ; $, so a source under Program Files (x86) is refused, noted in the script's help). Preconditions: scripts/build-vs-extension-vsix.ps1 and the VS Code VSIX build have run, and the package is a Debug build (build-package.ps1 -Configuration Debug); populate documents this and does not verify it. Steps: refuse a relative -SourceFolder; refuse a source equal to or inside the staging root; reject reparse points across the source tree, including nested and parent junctions; require AiDevHelpers.Host.exe and AiDevHelpers.MCP.Http.exe. Before any delete, require the staging root to exist with the exact Unit 1 owner and DACL and not be a reparse point; never create it here; no destination parameter. Empty the root without following links; copy file by file, rechecking each path (or opening without following reparse points); compare the copied set with the checked set. Any failure empties the root, exits non-zero, and Unit 4 stops unless populate exits 0. No content verification: the trust is the chat yes plus the broker manifest, accepted by the user; the broker's walk checks owner, ACL and reparse points only. Structure: functions taking source and destination with an injected security judgement, tested on temp folders; the same try/catch, pin-check-first, elevation-check and exit-code skeleton as Unit 1.
- [ ] Red: missing Host.exe refused; missing MCP.Http.exe refused; nested or parent junction in the source refused; relative source refused; source equal to or inside the staging root refused; root with a wrong owner or DACL or a reparse point refused before any delete; a stale file removed; a failed copy empties the root and exits non-zero.
- [ ] Red: pin tests as in Unit 1 for populate.
- [ ] Green: implement; tests green in the worktree.

### Unit 3: Manifest and approvals for the two staging scripts
Status: pending

Depends: 1 and 2. Adds both scripts to .aidevhelpers/elevated.json with exact args: staging-root-create takes none; staging-root-populate takes -SourceFolder with a wildcard value (accepted risk, recorded in the plan). Lists both pin files under pins. Runs approve-all once after a chat yes.
- [ ] Test: each staging script entry has exact args and the pins list; the only wildcard is populate's -SourceFolder value.
- [ ] Run approve-all for the worktree with a chat yes and one UAC prompt.
- [ ] Tests green.

### Unit 4: Install from the staging root and record the follow-up
Status: pending

Depends: 1, 2 and 3. Runs staging-root-create (exit 0 required; exit 5 means a root already exists: stop and report, do not repair here), then staging-root-populate -SourceFolder (the verify-wip Debug package from wip), then service-install.ps1 -SourceFolder %ProgramData%\AiDevHelpersStaging. After create, read the root's owner and DACL from the elevated process. Records the remaining follow-up (signed release packages, stage-package, uninstall, repair of a bad root) in docs/plans/2025-12-25-service-install-source-v2.md Unit 3 and in docs/plans/2026-12-26-service-install-staging-followup.md.
- [ ] Each elevated step runs only after the user's yes in chat, with one UAC prompt each.
- [ ] Service install reports the entries Approved; the plan's Unit 3 follow-up is updated.
