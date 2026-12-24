# Timer registry, timer_list and the events extension (MCP Core)

Status (2026-12-15): units 0 to 5 committed on `feat/timer-registry`; unit 6 merged into local `wip` (lite gate only). Open: the cross-owner HTTP isolation test (no HTTP harness in the repo; isolation is covered at route level), and the elevated `gate-tpm` step, which needs the user's UAC approval.

Closed 2026-12-23: the cross-owner HTTP isolation test is `TimerHttpIsolationTests` (MCP.Http tests); `gate-tpm` passed 6 of 6 elevated.

Branch `feat/timer-registry` from `wip`. Worktree `F:\source\McpBridge-wt\timer-registry`.

## Decisions (user answers, 2026-12-15)

- Scope: serve `events/*` server-side, per SEP-3415 (`io.modelcontextprotocol/events`).
- Tool category: a new `timers` category. Touches the tray category list (`PolicyViewModel.cs:108-110`, `CountIn`) and its tests.
- Owner gone: remove an owner's timers only on ObjectDisposed or a closed session. A transient IOException keeps them.
- Idle TTL: 30 minutes by default. A timer may set a longer `idleTtlMinutes`, up to 1440 (24 hours); a higher value is refused.

## Protocol facts (SEP-3415, read 2026-12-15)

- Server declares `capabilities.extensions["io.modelcontextprotocol/events"]` (`{"listChanged": true}` or `{}`).
- Client declares per request `params._meta["io.modelcontextprotocol/clientCapabilities"].extensions["io.modelcontextprotocol/events"] = {}`.
- Methods: `events/list`, `events/poll`, `events/stream` (push: notifications `notifications/events/event|heartbeat|terminated`). Webhook `events/subscribe|unsubscribe` is out of scope.
- A server without the extension answers `events/*` with -32601.
- Target revision 2026-07-28. The spec uses `server/discover`, not `initialize`.

## SDK spike (unit 0, corrected 2026-12-15)

- Pinned SDK 2.4.0 is present: `F:\packages\NuGet\cache\modelcontextprotocol.core\2.4.0\lib\net10.0\ModelContextProtocol.Core.dll`. An earlier note said it was not cached; that was wrong.
- The DLL has `server/discover` and no events types (`events/*`, `io.modelcontextprotocol/events`, `notifications/events`).
- `SetRawHandler` and `ConfigureCustomRequestHandlers` appear only as symbol strings. They are not in `ModelContextProtocol.Core.xml`, so they are not public API. Do not build on them.
- Public routes: `ServerCapabilities.Extensions` (declare the capability), and `McpServerFilters.Message` with `IncomingFilters` (xml 12381-12420). An incoming filter can answer `events/*` before the default handlers. Without it, an unknown method returns -32601.
- Unit 0 proves the incoming-filter route with a red test: `events/list` answered, another method still -32601, and no extension declared gives -32601 for `events/*`.
- Unverified: how the client probe reads `_meta`. Unit 0 decides whether it reads the raw request in the filter or whether the SDK exposes `KnownClientCapabilities`.

## Units (order changed per review)

0. **Spike.** Red test for the incoming-filter route and for the capability declaration. Decide the client-probe route. Keep the tests.
1. **Registry core (no SDK dependency; commit with its lite gate).** `TimerRegistry` in `src/MCP/Core/src/Services/`. Lock around check-then-add. Inject `TimeProvider` and an `ITimerSink` seam so tests use `FakeTimeProvider` and a fake sink. Tests: per-owner ids (duplicate refused per owner only), owner-only cancel, caps (20 per session, 200 total), duration 1..1800 s, interval >= 1 s, one-shot fires once, repeating fires with no catch-up, owner removed only on disposed or closed, event queue capped at 50 per owner (oldest dropped), `List` returns the caller's timers and events only, no concurrency loss under parallel start.
2. **Idle TTL tests.** What counts as activity (start, poll, list, cancel). Boundary at 29:59 vs 30:00. A per-timer `idleTtlMinutes` above the default. Rejection above the bound. A live poll keeps a timer alive.
3. **Tools (red first).** `timer_start`, `timer_cancel`, `timer_list`. Category `timers`; `[McpServerToolType]` class registered with `.WithTools<TimerTools>()`; DI `AddSingleton<TimerRegistry>` and `AddHostedService` as in `McpServiceCollectionExtensions.cs:158-161`. Update `ToolCategoryCoverageTests`, `ToolPolicyTests`, `PolicyViewModelTests`, `SetToolPolicyScriptTests` as needed. Tests: tools obey the policy filter and `ServerControlGate` (a paused server refuses them). Safe or dangerous classification test.
4. **Delivery for clients without the extension.** Hosted tick (1 s `PeriodicTimer`) fires due timers and sends `LoggingMessageNotification` to the owner, awaited in try/catch with `stoppingToken`. Test: notification fires, a closed session does not break the tick. Do not copy the `MCP9005` pragma for the events path.
5. **events/* handlers.** Incoming filter from unit 0 answers `events/list`, `events/poll`, `events/stream` for timer events, only for clients that declared the extension. Tests: non-declaring client gets -32601; poll cursor, ack and replay; stream termination and heartbeat; cross-owner isolation over a real HTTP session.
6. **Gate and push.** Lite gate per unit before each commit. Commit the plan with unit 0. Merge into local `wip`, push the branch. Do not push `wip` unless asked.

## Open

- Resolved: `idleTtlMinutes` upper bound is 1440 (24 hours), user answer 2026-12-15.
- Client-probe route (unit 0).

## Live checks, 2026-12-24

Cross-owner HTTP isolation test added (`TimerHttpIsolationTests`). `gate-tpm.ps1` passed 6/6. Nothing open: done.
