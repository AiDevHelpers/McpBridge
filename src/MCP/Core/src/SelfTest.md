# Timers self test (MCP Core)

Run against a running server (tray or MCP HTTP) that has this build. Tools: `timer_start`, `timer_cancel`, `timer_list`. Events methods: `events/list`, `events/poll`, `events/stream`, sent only by a client that declares `io.modelcontextprotocol/events` in each request's `_meta`.

Use a fresh session for each run. Timers are in memory, so a server restart clears them.

## Tools

- `timer_start` (id = `t1`, seconds = 1, message = `hello`): PASS when the reply has `ok` true and `id` `t1`.
- `timer_list` after 2 seconds: PASS when `events` has one item with `timerId` `t1` and `message` `hello`. A second `timer_list` returns no events.
- `timer_start` (id = `t1` again): PASS when `ok` is false and `error` is `duplicate_id`.
- `timer_start` (seconds = 0): PASS when `ok` is false and `error` is `bad_duration`.
- `timer_start` (seconds = 1801): PASS when `ok` is false and `error` is `bad_duration`.
- `timer_start` (seconds = 1, idleTtlMinutes = 1441): PASS when `ok` is false and `error` is `bad_idle_ttl`.
- `timer_start` for 21 ids in one session: PASS when the 21st is refused with `error` `owner_cap`.
- `timer_cancel` (id = `t1`): PASS when `ok` is true. Cancelling it again: `ok` is false and `error` is `not_found`.
- From a second session, `timer_cancel` on a timer of the first session: PASS when `ok` is false and `error` is `not_found`.

## Policy and pause

- Set the `timers` category to `deny` in the tool policy, then call `timer_start`: PASS when the call is refused and `timer_start` is hidden from the tool list. Reset to `allow` afterward.
- `server_control_set` to paused, then `timer_start`: PASS when the call is refused with the paused message. Resume afterward.

## Push (clients without the extension)

- Client without the events extension, `timer_start` (seconds = 1), wait 2 seconds: PASS when a `notifications/message` (logging) arrives with `data.kind` `timers.fired` and `data.timerIds` contains `t1`. The message does not contain the timer's message text.

## Events (clients with the extension)

Each request carries `_meta` with `io.modelcontextprotocol/clientCapabilities.extensions["io.modelcontextprotocol/events"]` set to `{}`.

- `events/list`: PASS when `events[0].name` is `timers.fired` and `delivery` contains `poll` and `push`.
- `events/poll` (name = `timers.fired`, cursor = null): PASS when `events` is empty and `cursor` is the owner's current head, as a string.
- After a timer fires, `events/poll` (name = `timers.fired`, cursor = `0`): PASS when `events` has the fired timer and `cursor` is its `eventId`. Repeat the same poll: PASS when the same events come back (replay).
- `events/poll` (name = `timers.fired`, cursor = `abc`): PASS when the reply is error `-32602`.
- `events/poll` (name = `timers.fired`, cursor = `999`, ahead of the log): PASS when the reply is error `-32602`.
- `events/poll` (name = `other.event`): PASS when the reply is error `-32023`.
- `events/stream` (name = `timers.fired`, cursor = `0`, heartbeatMs = 15000, maxAgeMs = 2000): PASS when the first notification is `notifications/events/active`, then the fired timer arrives as `notifications/events/event`, and the final frame is a result with `resultType` `complete` after about 2 seconds.
- A client that cancels its `events/stream` request: PASS when no final result arrives.
- A client that does not declare the extension, `events/poll` (name = `timers.fired`): PASS when the reply is error `-32601`.
- Two sessions: a timer fired in session A never appears in session B's `events/poll` or `timer_list`.

## Idle

- A session with a 1-minute timer and no activity for 31 minutes (idleTtlMinutes not set): PASS when its timers are gone. Any `timer_list` or `events/poll` in that window keeps them.
