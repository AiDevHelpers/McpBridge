# Plan: per-project build and test status, with a heartbeat

Date: 2026-11-29. Status (2026-12-07): reopened to carry the open items folded in from 2026-11-21-follow-on-work and 2026-11-25-event-filtering. Units 1 to 4 done and live-checked (2026-12-02); unit 5 (docs) and the open items below remain.

## Goal

While `ide_build` or `ide_run_tests` runs, the calling AI sees each project's status as it happens, and sees that the call is alive even when nothing has finished. A stuck build is reported as stalled, not idle. The final tool result is unchanged.

## Research

- **MCP delivery (C# SDK 2.4.0, the version in `AiDevHelpers.MCP.Core.csproj`).** Progress is sent as `notifications/progress`. It only goes out when the request carries a `progressToken`, so the client must ask for progress. The server sends it through the `McpServer` notification path, as `RepoOpenService` and `TestingState` already do. The spec lets a server skip progress, so clients must not depend on it. Confirm the exact 2.4.0 call (`SendNotificationAsync` vs `NotifyProgressAsync`) in code before building. Sources: [C# SDK progress concept](https://csharp.sdk.modelcontextprotocol.io/concepts/progress/progress.html), [MCP spec: progress](https://modelcontextprotocol.io/specification/2025-06-18/basic/utilities/progress).
- **Visual Studio per-project events.** `BridgeHost` subscribes `OnBuildBegin` and `OnBuildDone` on `_dte.Events.BuildEvents` (`BridgeHost.cs:226-227`, unhooked at `:80-81`). The `BuildEvents` interface also has `OnBuildProjConfigBegin` and `OnBuildProjConfigDone`, which fire per project configuration. Delegate signatures (from the EnvDTE 17.14 interop, checked in review): Begin `(Project, ProjectConfig, Platform, SolutionConfig)`; Done adds `bool Success`. `Project` is the unique name (a solution-relative path), not a display name. Database and legacy project types can send empty strings. Up-to-date projects may not raise events, so a begin/done count can be short. Sources: [BuildEventsClass.OnBuildProjConfigBegin](https://learn.microsoft.com/en-us/previous-versions/visualstudio/visual-studio-2010/fc6113c2(v=vs.100)), [OnBuildProjConfigDone](https://learn.microsoft.com/en-us/previous-versions/visualstudio/visual-studio-2010/ba81c8at(v=vs.100)). These are older docs; the current VS API may differ.
- **Test status per project.** Not researched. The bridge has no per-project test event today. Open item.
- **VS Code.** `events.ts` already maps task start and end to `buildBegin` and `buildDone`, per task, not per project. An approximate per-task status is possible; exact per-project status needs more work.

## Decisions (defaults, change if wrong)

1. Events go two ways: a progress notice on the running call, and the same event in `ide_read_events`. Both, as the user chose.
2. Heartbeat: the calling AI sets the interval with an optional `progressIntervalSeconds` argument on `ide_build` and `ide_run_tests` (default 15, range 5 to 300). Each notice carries the current project (if known), the elapsed time, and the last event's age.
3. Stalled: the calling AI sets the threshold with an optional `stallSeconds` argument (default 60, range 10 to 3600). No new event for that long sets `stalled: true` in the heartbeat. It is a flag, not a cancel.
3a. Event filter: the calling AI can pass `progressEvents` (for example `["projectBuildBegin","projectBuildDone"]`) to choose which events reach the notices. Default is both project events. `ide_read_events` still keeps all of them.
3b. The server holds no intervals of its own. Defaults apply only when the caller sends nothing, and the caller's values are validated against the ranges above.
4. Progress value: a counter that rises on each notice, as the spec asks. Total is the project count when known.
5. Noise: a project event is sent once when it starts and once when it ends. No per-file or per-output lines.

## Units

### Unit 1: per-project build events (VS bridge)

Status: done. Live check on a two-project solution (2026-11-29): projectBuildBegin and projectBuildDone for each project, between buildBegin and buildDone, with Ok true on done. Keys are camelCase on the wire (checked by unit test and by the live check on the reinstalled server).

- Add `BuildEventPayloads` (pure mapper, net48, in `src/Installers/Vs2026/Core/src`) with `Begin(project, projectConfig, platform)` and `Done(project, projectConfig, platform, success)`. It returns the anonymous payload. The mapper keeps the field mapping testable; the EnvDTE handlers stay in `BridgeHost`.
- In `BridgeHost.cs`, add named handlers `OnProjectBuildBegin` and `OnProjectBuildDone` (the file's comment at `:106` forbids lambdas, since they cannot be unhooked). Subscribe in the block at `:222-227`, unhook in `Dispose` at `:78-83`. Publish `projectBuildBegin` and `projectBuildDone`.
- `IdeTools.cs`: add both names to `DefaultEventNames` (`:21-24`) and to the `ide_read_events` description (`:1761`). Without this, the default read hides them.
- Docs: add both names to `src/Common/src/Resources/mcp-tools.md`, `docs/ide-bridge.md` (`:309`), and `conformance/protocol.md` (`:123`). Note that VS Code does not emit them until Unit 4.
- Tests: `BuildEventPayloadsTests` in `src/Installers/Vs2026/Core/tests` (field names, `ok` flag, empty-string input passes through). Live check: build a two-project solution and read the events. The live check is the only test of the real EnvDTE mapping.

Done when: tests pass and `ide_read_events` shows one begin and one done per project that VS actually builds (up-to-date projects are skipped and produce no pair).

### Unit 2: heartbeat and stalled flag (MCP)

Status: code done. Live check passed on the reinstalled server (2026-12-01): `ide_read_events` accepts `progressSinceSeq`; a two-project `TwoProj.slnx` build gave projectBuildBegin and projectBuildDone for both projects with camelCase keys and `ok` true on done, and the `progress` array held four entries (a begin and a done per project). Heartbeat entries during a long call: observed live (2026-12-02): a build with a 25 s pre-build step and `progressIntervalSeconds` 5 wrote heartbeats at 5, 10, 15, 20 and 25 s, with `stalled` true once the gap passed `stallSeconds` 10. Decided 2026-11-29: MCP-side heartbeat and stalled entries go in a separate `progress` array on `ide_read_events`, with their own `progressSinceSeq` argument and `last_progress_seq` reply field. Bridge event seq and paging stay as they are (no shared sequence). Project status from the bridge's per-project events is copied into the same array during the call. Client progress notices verified live (2026-12-02, after the shim fix, `5468fbe`, on `wip` as `f482fe8`): through the installed shim, a 25 s build gave a notice every 5 s, before the final result. Before the fix the shim held the whole reply until the call ended.

- In `IdeTools.IdeBuild` and `RunTestsAndSummarizeAsync`, when the caller gives a `progressToken`, start a timer that sends a progress notice every 15 s until the call returns.
- Each notice carries `phase`, `project` (last begun project), `elapsedSeconds`, `lastEventSeconds`, and `stalled`.
- Project begin and end events are sent at once, as they arrive, not only on the timer.
- The timer stops in a `finally` and on cancellation. Final result unchanged.
- Add the optional `progressIntervalSeconds`, `stallSeconds` and `progressEvents` arguments to `IdeBuild` and `IdeRunTests`, with the ranges in Decisions. Invalid values are refused with a clear error, not clamped silently.
- Tests: a fake event source and a fake notifier. Heartbeat cadence from the argument, stalled flag at the argument's threshold, default values when the arguments are absent, invalid values refused, event filter applied, no notice when no token is given, timer stops when the call ends.

Done when: tests pass and a live build shows heartbeats in an MCP client that asks for progress.

### Unit 3: test status per project (research first)

- Research how Test Explorer reports per-project results in VS 2026. Then add `projectTestDone` with `project`, `passed`, `failed`, `skipped`.
- Research done (2026-11-29, Microsoft Learn): Test Explorer groups results by project in the UI, but no public event reports a project's test completion. The public EnvDTE build events cover builds only.
- Probe (2026-11-29, throwaway branch, not merged): the internal `ClientSession.OnStoreUpdated` event fires with `TestUpdate` messages (`ViewId`, `Action`, `UpdatedNodeId`). It carries no project or pass/fail data, so it can't give per-project status. Rejected.
- Decision (user, 2026-11-29): derive at run end, with no internal API. In `dotnet test` mode, each test project writes its own TRX file. `TrxProjects` groups outcomes by the test assembly each test runs from. The `ide_run_tests` and `ide_get_test_results` replies carry `projects` (passed, failed, skipped per project).
- Limit: the default TestExplorer mode has no per-project counts, because its output pane only gives run totals. Documented in `mcp-tools.md`.
- Built: `TrxProjects` with a unit test (583/583 MCP Core tests pass). Live check passed (2026-12-02): `ide_run_tests` with `project` ProjT returned `projects` [{ProjT, passed 1, failed 0, skipped 0}] and the TRX was written. Only one test project ran in that check. A second check (2026-12-02) ran ProjU with one pass and one fail: `projects` [{ProjU, passed 1, failed 1}]. A single run across two test projects needs the DotnetTest server mode; TestExplorer mode gives no per-project counts.

### Unit 4: VS Code per-task status

Status: done (2026-12-02). `taskBegin` (name) and `taskDone` (name, ok) per VS Code task, via `taskBeginPayload` and `taskDonePayload` in `taskEvents.ts` (unit tests; 134/134 extension tests pass). `ok` comes from `onDidEndTaskProcess` exit code, null for a task with no process. Live check (2026-12-02): a VS Code task that exits 3 gave `taskBegin` then `taskDone` with `ok` false, read through `ide_read_events` (VS Code instance found by `ide_list_instances`).

- In `events.ts`, emit `taskBegin` and `taskDone` per task, with the task name and `ok`. Same heartbeat as Unit 2 if the extension bridge carries it; otherwise MCP-side only.
- Lower priority. Do after Unit 2 is live.

### Unit 5: docs and self test

- `mcp-tools.md`, the `SelfTest.md` for the IDE tools, and `CHANGELOG.md`.

## Verification

- Unit tests per unit.
- Live check: VS bridge, a two-project build and a test run. Read `ide_read_events` and watch the progress notices from a client that asks for them.
- Note: `ide_build` currently blocks the caller; some clients may time out on a long call. The heartbeat is the fix for that, so check it with a build longer than the client's default timeout.

## Open items

- Does the calling client (Claude Code, desktop app) show progress notices? Answered 2026-11-29: no / not sure. Unit 2 still builds the progress notices (clients that ask for them get them), and the heartbeat and stalled state also go to ide_read_events (the "Both" delivery), which is the path that works without notice support. Live check of notices passed (2026-12-02, see Unit 2). The `ide_read_events` progress-array check passed on 2026-12-01 (see Unit 2).
- Per-project test events in VS: research needed (Unit 3).
- Stalled threshold of 60 s and heartbeat of 15 s are defaults. A long link step can exceed 60 s without a new event, so it may flag a healthy build. Confirm the threshold.
- Plan is untracked in this checkout (`feat/tray-unit8-services`). Move it to its own branch before committing.
Folded in from 2026-11-21-follow-on-work (2026-12-07):
- Phases 2 and 4: live IDE checks (VS Code git API path deferred; VS live check pending).
- Phase 6: lite gate and full gate run end to end.
- Phase 8: re-verify docs and DocsMatchCodeTests.
- Server restart signal: not yet audited.

Folded in from 2026-11-25-event-filtering (2026-12-07):
- Unit 5 ide_build waitSeconds: superseded by the progress events in this plan; confirm and close.
- Unit 6: replaced by this plan; no separate work.
- Unit 7 docs and self-test: confirm.
