# Timer owner key from folder and client name

Status (2026-12-25, checked against wip): code is on wip (shim X-Timer-Owner header, HTTP host SessionOwners, TimerOwner). Shim tests pass (46). The MCP.Http tests were not run in this check.

## Goal

Timers keep one owner across an upstream session reopen. The owner key is the shim's working folder plus the MCP `clientInfo.name`.

## Decisions

- Owner key = hash of `<folder>|<clientInfo.name>` (SHA-256, hex, first 32 chars). Hashing keeps non-ASCII paths out of headers and out of `endpoint.log`. Sent by the shim as header `X-Timer-Owner`.
- The shim computes the key once, when it remembers the `initialize` line, so the reopen replay sends the same value. If the client name is missing, no header is sent and the raw session id is the owner (current behaviour).
- Header is trusted only when auth is on and the request comes from loopback. Otherwise it is ignored and a warning is logged.
- Known limit: two chats in one folder with the same client name share timers.
- Two live sessions under one key: push goes to the newest live session. Removing a session's entries only happens when its session id matches the stored entry, so ending the older session does not break the newer one. Plan ownership tokens stay per session.

## Units

1. Shim (`src/MCP/Shim/src/McpRelay.cs`): compute the hashed key in `RememberHandshake` (lines 103-113) from the working folder and the `clientInfo.name`; send `X-Timer-Owner` on every upstream request, including the reopen replay (lines 127-136). Red tests in `tests/McpRelayTests.cs`: (a) a reopened session sends the same header value; (b) no client name gives no header.
2. HTTP host (`src/Tray/MCP.Http/src/Program.cs`):
   - `ConfigureSessionOptions` (line 45) reads `X-Timer-Owner` for the new session (it runs once per new session).
   - `RunSessionHandler` (line 62) records session id -> owner key and registers the server with the owner in `ControlSession` at session start, not at the first tool call.
   - The middleware sits after `McpGate` (lines 105-132) and before `MapMcp` (line 168), and only records when auth is on and the peer is loopback.
   - Session end: the `finally` at lines 68-71 clears the session's own entries (by session id), never calls `registry.Forget`. The 30-minute idle expiry is by session id, so it cannot remove the newer session's entries.
   - Red tests: (a) owner recorded from a request with the header; (b) no header records nothing; (c) header with no session id records nothing; (d) header rejected when auth is off or peer is not loopback.
3. Core:
   - `ServerControlRuntime.cs` (`ControlSession.Remember`, lines 36-49; `ServersBySession`): key-to-sessions lookup returns the newest live server and skips disposed ones. Removal on session end by session id.
   - `TimerTools.cs` (`OwnerOf`, line 85), `TimerTickService.cs` (`TimerNotifications.For`, line 56) and `TimerEventsRoute.cs` (line 76, `context.Server.SessionId`): one owner resolver, mapping a server to its owner key (or its session id when none is recorded). `TimerEventsRoute.Install` gets the resolver; `Configure(sp)` (line 91) passes it.
   - Red tests: `tests/Tools/TimerToolsTests.cs` (second session with the same key sees the first session's timers); `tests/Services/TimerDeliveryTests.cs` (push reaches the newest live session for the key, and skips a disposed one; a timer does not drop when its first session ends); `tests/Services/TimerEventsRouteTests.cs` (events/poll reads the owner key's log).
   - Red test: ownership tokens remain per session (`ServerControlRuntime.cs` lines 72-80).

## Open

- None blocking. Shim-side fallback when `clientInfo.name` is missing is the raw session id (see Decisions).
