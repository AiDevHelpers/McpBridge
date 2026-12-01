# HTTP MCP auth: OAuth with tray approval

Parent: `docs/plans/2026-11-27-tray-consolidated.md` (spike B, decision 8). Decision 8 says there is no bearer token and the listener is loopback only. This plan adds OAuth so Claude Code (and other HTTP clients) can connect, and keeps loopback binding. It changes decision 8: record that in the consolidated plan when this lands (see "Consolidated plan edits").

## Why

- Claude Code starts sign-in only after `/mcp` returns 401 with `WWW-Authenticate: Bearer resource_metadata="..."`. It then runs OAuth on the user's machine. A static token or header does not start that flow.
- Sources: [Anthropic lazy-authentication docs](https://claude.com/docs/connectors/building/lazy-authentication), [MCP authorization spec 2025-11-25](https://modelcontextprotocol.io/specification/2025-11-25/basic/authorization).
- The Claude Code login failure seen on 2026-11-29 is Anthropic's own login, not this server. It is fixed with `claude /login`, not here.

## Design

The MCP.Http process (user session) becomes its own authorization server on loopback. The tray is the approver.

- `GET /.well-known/oauth-protected-resource` (RFC 9728): `resource` = `http://127.0.0.1:<port>/mcp` exactly as the client enters it; `authorization_servers` = `["http://127.0.0.1:<port>"]`; `bearer_methods_supported` = `["header"]`.
- `GET /.well-known/oauth-authorization-server` (RFC 8414): issuer, `authorization_endpoint`, `token_endpoint`, `registration_endpoint` (DCR only, see decision 5), `code_challenge_methods_supported` = `["S256"]`, `client_id_metadata_document_supported` = `false`.
- `POST /register` (DCR): only if unit A shows Claude Code needs it. Store the client's name, redirect URIs and registration time. Cap registered clients (see Limits).
- `GET /authorize`: validate client, redirect URI (exact match, see Redirect rules), PKCE `S256`, `state`, and `resource` (must equal the `/mcp` URL). Create a pending approval bound to (client, redirect URI, code challenge, state hash, resource) with a nonce, expiring after 30 s, single use. Send it to the tray over the approval pipe (new request kind `client-connect`). Tray answers Allow or Deny. Allow → one-time code (60 s, single use) → redirect to the client's `redirect_uri` with `code` and `state`. Deny, timeout or no tray → error redirect (fail closed).
- `POST /token`: `authorization_code` (verify PKCE verifier, `resource` must match the one bound at authorize) and `refresh_token` grants. Access token: 32 random bytes, base64url, stored only as a SHA-256 hash. Access lifetime 1 hour; refresh token 30 days, rotated on every refresh. Responses carry `Cache-Control: no-store`.
- `/mcp`: no valid bearer → 401 with `WWW-Authenticate: Bearer resource_metadata="<url>", scope="mcp"`. The bearer check checks the token's grant on every request, not only at initialize. `/healthz`, `/.well-known/*`, `/register`, `/authorize` and `/token` are exempt from the bearer check. Host and Origin checks stay, and run before the bearer check. No CORS.
- Storage: `%LOCALAPPDATA%\AiDevHelpers\mcp-http\clients.json`, written with DPAPI (CurrentUser). Holds client records, and hashes of codes, access tokens and refresh tokens. No plaintext secret is written. DPAPI protects against other users only, not against other processes running as the same user; the plan does not claim more.
- Dangerous tools keep the per-call tray confirmation (decision 7). Auth does not replace it.
- Stdio is unchanged.

### Redirect rules
- Allowed: `http` on `127.0.0.1` or `localhost` only, with an exact path. Scheme and path match exactly. The port may vary only for loopback, and the port is recorded at registration or first use (exact value to be confirmed by unit A).
- Also allowed: the exact URI `claude://claude.ai/mcp-auth-callback/sdk`, which the Claude desktop SDK registers (observed 2026-11-30). Decided 2026-11-30: accept this one exact URI; no other custom schemes.
- Any other host, scheme or path is rejected before the approval prompt is shown.

### Limits
- One pending approval at a time; further requests queue or get a 429 (decide in unit F).
- Maximum registered clients: 20. Maximum pending approvals: 5. Both are checked before the prompt.

### Reuse and revoke
- A rotated refresh token that is presented again revokes the whole grant (reuse detection).
- Revoke removes the client's tokens and closes its live MCP sessions at once. `Mcp-Session-Id` is tied to the token's grant, and the grant is checked on every request.

Tray:
- Approval window (existing `ApprovalWindow`) shows: client name, redirect URI with host and port, registration time, the request start time, and a flag "unverified name" (the name is not an identity). Buttons: "Allow once" / "Deny" (no "always" for connections).
- New "Clients" list on the Status window: name, approved date, last used, Revoke. Strings in `Strings.resx`.

## Decisions (recommended, change if you disagree)

1. Approval is per connection grant: each new authorization asks once. Refresh does not ask again. Revoke asks again on the next connect.
2. Storage is DPAPI CurrentUser, not ProgramData: the token belongs to the logged-on user, and the process runs in that session.
3. Access 1 hour, refresh 30 days with rotation and reuse detection.
4. Scope: one scope, `mcp`.
5. Client registration: DCR only, with no outbound fetch from the loopback server. Client ID metadata documents (CIMD) are not supported, because they would make the server fetch a client-supplied HTTPS URL (outbound SSRF risk). Whether Claude Code falls back to DCR when CIMD is not offered is unverified; unit A must confirm it. If it does not, stop and ask before going further.
6. `resource` (RFC 8707, per the 2025-11-25 spec as summarised in the search, unverified against the spec text): accepted on authorize and token, must equal the `/mcp` URL, and is stored with the code and token.
7. Issuer and `resource` must match the Host the client used, byte for byte. Support `127.0.0.1` and `localhost` both, and test both. Whether Claude Code accepts an `http` issuer is unverified; unit A must confirm it.

## Units (each: failing test first, red run recorded, then the code)

Order: A, B, C, D, E, F, endpoints, G, H.

### Unit A: spike against Claude Code (before code)
- Throwaway logger (scratchpad only, not in the repo). Returns 401 with `resource_metadata` and minimal metadata. Run `claude mcp list` against it (it shows "needs authentication" and makes the discovery requests without the Anthropic login), then an interactive `/mcp` sign-in if one is available. Record: which registration it uses (DCR, CIMD or none), the redirect URI and port it uses, whether it sends `resource`, the token request shape, and whether it accepts an `http` issuer.
- Done-state: observed requests written into this plan. No production code.

**Observed 2026-11-29 (`claude mcp list` against the logger, Claude Code 2.1.236):**
1. `POST /mcp` with no Authorization, a JSON-RPC `server/discover` probe, protocol `2026-07-28`. The logger answered 401 with `WWW-Authenticate: Bearer resource_metadata=...`. The probe ID was `server-discover-probe-1`.
2. `GET /.well-known/oauth-protected-resource`, then `GET /.well-known/oauth-authorization-server`.
3. `POST /register` (DCR, used), body: `client_name` "Claude Code (authspike)", `redirect_uris` `["http://localhost:3118/callback"]`, `token_endpoint_auth_method` `none`, `application_type` `native`. Port 3118 was fixed in this run; whether it varies is not yet known.
4. Nothing after `/register`: `mcp list` does not open a browser, so `/authorize`, `resource` and the token request are still unobserved. They need an interactive `/mcp` sign-in.
**Observed 2026-11-30 (interactive `/mcp` sign-in from the Claude desktop app, SDK client Bun/1.4.4, against the logger):**
5. Discovery: `GET /.well-known/oauth-protected-resource` and `GET /.well-known/oauth-authorization-server`, each twice.
6. `POST /register` (DCR, used), body: `client_name` "Claude Code (authspike)", `redirect_uris` `["claude://claude.ai/mcp-auth-callback/sdk"]`, `grant_types` `["authorization_code","refresh_token"]`, `response_types` `["code"]`, `token_endpoint_auth_method` `none`, `application_type` `native`.
7. Nothing after `/register`: no `/authorize`, `/token`, or `resource` seen. The desktop app did not reach the authorize step in this run.
8. The sign-in URL on `http://127.0.0.1:5100/authorize` was refused by Claude's desktop app: "Refused to open sign-in URL for authspike: must be https" (observed 2026-11-30). The authorization server must serve https. Decided 2026-11-30: use a local https certificate trusted by Windows (CurrentUser Root store) on `127.0.0.1` and `localhost`, not a public tunnel. This replaces the earlier `http` issuer assumption (decision 7): the issuer and all endpoints are `https://127.0.0.1:<port>`.
- Answers so far: DCR is used (decision 5 holds, no CIMD fallback seen). The `http` issuer was accepted up to registration. Client uses the 2026-07-28 protocol version, newer than the 2025-11-25 spec cited in this plan; check the spec for what changed.
- Still open: `resource` on authorize and token; the redirect port and whether it varies; the token request shape; how Claude Code handles a 401 from `/mcp` after sign-in.
- Closed 2026-11-30 by decision, not observation: the user chose to finish unit A from the MCP spec and Claude docs instead of an observed sign-in. Those items stay unverified until unit H. Use the spec's `resource` parameter (RFC 8707) on authorize and token, the port recorded at first use, the standard `authorization_code` token request (`code`, `code_verifier`, `redirect_uri`, `client_id`, `resource`), and a 401 from `/mcp` with `WWW-Authenticate` on every request. Unit E stays gated until unit H passes.
- Blocked observations (need HTTPS trust, see decision 8): `/authorize`, the token request and the post-sign-in 401 handling. Re-check them in unit H.

### Unit B: token store
- `ClientTokenStore`: issue, verify (hash compare), refresh with rotation and reuse detection, revoke, expiry. DPAPI round trip.
- Tests: `IssuedTokenVerifies`, `TokenStoredAsHashOnly`, `ExpiredAccessRejected`, `RefreshRotatesAndOldRefreshFails`, `ReplayedRefreshRevokesGrant`, `RevokeRemovesTokens`, `StoreFileIsDpapiProtected`, `StoreFileHasNoPlaintextSecret`.

### Unit C: PKCE and code store
- `AuthCodeStore`: single-use codes, 60 s expiry, S256 verifier check, `resource` bound to the code.
- Tests: `WrongVerifierRejected`, `CodeUsableOnce`, `CodeExpiresAfter60s`, `PlainMethodRejected`, `ResourceMismatchRejected`.

### Unit D: metadata documents
- Protected resource and authorization server metadata JSON, built from the request Host (allowed hosts only).
- Tests: `ResourceMatchesMcpUrlExactly`, `AuthorizationServerAdvertisesS256`, `ProtectedResourceListsAuthServer`, `NoCimdAdvertised`, `LocalhostAndLoopbackBothWork`.

### Unit E: /mcp bearer check
- Middleware: missing or bad token → 401 with `WWW-Authenticate` (with `resource_metadata` and `scope="mcp"`); good token → pass through. Grant checked on every request.
- Tests: `NoTokenGets401WithMetadataPointer`, `BadTokenGets401`, `ValidTokenReachesMcp`, `RevokedGrantGets401OnNextRequest`, `HealthzOpenWithoutToken`, `WellKnownOpenWithoutToken`, `HostAndOriginCheckedBeforeBearer`.

### Unit F: approval over the pipe
- New `client-connect` request in the approval protocol: nonce, and hash of client name, redirect URI, challenge, state hash and resource. Protocol version bumped, and the tray handles unknown kinds by denying. Tray prompt; deny on timeout (30 s), on a missing tray, or on any error. One prompt at a time; caps from Limits.
- Tests: `DenyWhenTrayMissing`, `DenyOnTimeout`, `AllowIssuesCode`, `DenyRedirectsWithError`, `NonceMustMatch`, `ReplayedApprovalRejected`, `PendingExpiresAfter30s`, `CapsEnforced`, `UnknownKindDenied`.

### Unit endpoints: /authorize, /token, /register
- Wires units B–F into the HTTP endpoints.
- Tests (in-process client, real PKCE flow end to end): `FullFlowIssuesWorkingToken`, `DenyFlowRedirectsWithError`, `RegisterValidatesRedirects`, `TokenResponseHasNoStore`, `BodySizeAndContentTypeChecked` on `/token` and `/register`.

### Unit G: tray Clients list
- Clients list with Revoke, last-used time, strings in `Strings.resx`. `string_scan`, `resx_check`, `localization_sync_check`.
- Tests: `RevokeRemovesClient`, `RevokeClosesSessions`, `ListShowsLastUsed` (view model).

### Unit H: end-to-end (manual, recorded in the plan)
- `claude mcp remove spikeb-http`; `claude mcp add --transport http <name> http://127.0.0.1:5058/mcp`; `/mcp` in Claude Code → browser sign-in → tray prompt → Allow → tools list shows `ide_list_instances`.
- Pass criteria, each recorded with the observed result: Allow works; Deny gives a client error; no tray gives a client error; Revoke makes the next call ask again and closes the open session; refresh works without a prompt.
- Screenshots in `docs/` only if the user asks.

## Consolidated plan edits (land with the unit that causes them)
- Decision 8: replace "no bearer token" with the OAuth model and link this plan (unit endpoints).
- Decision 7: the per-call confirmation stays the real control for dangerous tools; note that connection approval is separate.
- "No CORS" design line: unchanged, but state that the Origin check runs before the bearer check.
- Open item 2 (HTTP opt-in per client): update once unit H passes.
- `ApprovalWire` protocol: version bump and the new request kind, noted in unit F.

## Risks

- Claude Code's registration method, callback port and issuer handling are not yet confirmed (unit A decides).
- A loopback authorization server with a tray prompt means any local process can ask for approval. The prompt shows the redirect URI and flags the name as unverified. This is the same trust level as the existing approval pipe, with the extra checks above.
- DPAPI does not protect against other processes running as the same user.
- If `clients.json` cannot be read, all clients are signed out (fail closed).

## Process notes
- Test the real sign-in path (`/mcp` in an interactive Claude Code session, or the discovery logger), not the headless `claude -p` path, which fails at Claude Code's own login.
- Record unit A and unit H observations in this plan as they happen.

## Status

- Plan written 2026-11-29; updated the same day with the Sonnet review findings.
- Unit A: closed from spec and docs (see Unit A notes above).
- Unit B: done (ClientTokenStore, 26388b2). 22/22 tests.
- Unit C: done (AuthCodeStore, 8 tests; red run was a missing-type build failure, green 30/30).
- Unit D: done (AuthMetadata: protected-resource and authorization-server documents, origin check; 13 new tests, 43/43 green). Endpoints not wired yet.
- Unit E: done (McpGate: Host, then Origin, then bearer on /mcp; 11 new tests, 54/54 green). Wired in Program.cs: /mcp now returns 401 with the resource_metadata challenge until a token can be issued (unit endpoints). Live check on :5099: /healthz 200, /mcp 401 with challenge, well-known 404 (endpoints not yet wired).
- Unit F: server side done (ClientConnectApproval: client-connect wire v2, approver with 30 s limit, one prompt at a time, 5 pending, 20 registered, nonce and digest echo, reply consumed once; 12 new tests, 66/66 green). Wire version is on ClientConnectWire; ApprovalWire is unchanged.
- Unit F tray prompt: done. ClientConnectWire moved to MCP.Core (shared with the tray). The pipe host answers client-connect lines through decideConnect; unknown kinds get no reply (deny). ClientConnectWindow: client name flagged unverified, redirect host and port, requested time, Allow once or Deny, 30 s expiry denies. Tests: 4 new tray pipe tests; Core 601/601, MCP.Http 66/66. Tray: 125 pass, 1 environmental failure (QuitClientTests expects no service; the AiDevHelpers service is running here). Prompt window not yet seen live.
- Unit endpoints: done. OAuthEndpoints (register, authorize, token) and HttpAdapter wired in Program.cs, plus the two discovery documents. 6 new tests; MCP.Http 72/72 green. Smoke on :5099: well-known 200, register 201, authorize denied with no tray (302 error=access_denied), token error 400 with no-store.
- Deviations to review: client records are in registered-clients.json (DPAPI), not clients.json, which keeps the grants. Redirect port must match exactly (no port variance yet). /authorize requires a non-empty state.
- Not verified: an approved sign-in end to end, which needs the tray to answer; and Claude Code against the endpoints (unit H).
- Unit H, sign-in attempt 2026-12-01: Claude refused the http authorization URL ("must be https"). Server gained an opt-in https listener (Http:PfxPath, Http:PfxPassFile). With the self-signed localhost cert, https discovery works from curl, but Claude fails to connect: UNABLE_TO_VERIFY_LEAF_SIGNATURE. Sign-in is blocked until the https endpoint has a publicly trusted cert (needs a domain from the user).
- Unit H parked 2026-12-01 (user decision): no publicly trusted cert yet. Test entry AiDevHelpers-authtest removed; dev tray and dev server stopped; installed tray restarted.
- Unit G: done. Client admin pipe (AiDevHelpers.ClientAdmin.<sid>, ClientAdminWire v1) served by the MCP server: list, and revoke that removes the client record and its tokens (the gate refuses the next request). Tray: Clients tab in the main window with Revoke per row and Revoke all (each confirmed); the list refreshes every 5 seconds (the Refresh button was removed). Last-used is kept in memory, so it resets on restart. Tests: Core 605/605, MCP.Http 76/76, tray 129 pass with the same environmental QuitClient failure. Not seen live: the tab, and the list against a running new server (the installed server is the old build, so the tab shows unavailable until it is installed).
- Shim shipped (2026-12-01): `AiDevHelpers.MCP.Shim.exe` is in the package and installs to `C:\Program Files\AiDevHelpers`. Claude's AiDevHelpers entry now runs the installed shim (stdio); it connects.
- Decision (2026-12-01): the stdio shim is the auth path for Claude. The shim signs in as an approved client (tray approval) and relays to the HTTP server on loopback, so Claude never runs an HTTP sign-in and no https or public certificate is needed. Unit H (Claude's own HTTP sign-in) is superseded and the certificate work is on hold.
- Next: verify the shim path end to end (Claude session calls a tool through the shim); unit H is not needed for that.

### Changes since the plan was written (2026-12-01)
- **Always allow (reverses the plan's "no always for connections"):** the connection prompt has an "Always allow" choice that applies to that one registered client only. Revoking the client clears it. Recorded on the client, persisted, and the `/authorize` step skips the prompt for it.
- **Stdio shim (`src/MCP/Shim`):** one stdio entry for Claude that relays each request to the HTTP server. It signs in as an approved client (the tray asks once, named from the caller's `initialize` clientInfo) and keeps its token DPAPI-protected. Several shims share the token file: a file lock serializes token use, and a refresh adopts the rotated token (refresh tokens are single-use). Tests cover two shims refreshing at once and two shims starting with no approved client.
- **Auth enforcement:** `Http:RequireAuth` (default on) can turn the bearer check off for localhost. It is off only when the user sets it, and Host and Origin checks stay on.
- **Tray UI:** Services page (Services heading, MCP Service block with state, start-mode dropdown Automatic/Manual/Disabled read from and set on the service, Extensions, Install Services); Status page (MCP Server title, status balls); the tray start setting moved to Settings; the tray icon is the ADH logo; install result is no longer shown on the next start. Pages use one reusable `ServicePage` layout.
- **Host:** fixed a crash on service stop and restart that left the tray down (a cancelled exit wait read `ExitCode` from a running process), and a second guard on the exit-code log line.
- **Tray XAML:** the status labels are bound one-way (two-way bindings to read-only properties crashed the tray at startup).

### Still open
- Unit H (end-to-end sign-in): blocked until a publicly trusted certificate exists.
- Consolidated plan edits: decisions 7, 8 and 13 and open item 2 are landed in `2026-11-27-tray-consolidated.md` (2026-12-01).
- Not verified live: the prompt window, the Clients tab, and the Services and Status layouts.
- Deviations to review: client records are in `registered-clients.json` (DPAPI); redirect port must match exactly; `/authorize` requires `state`.
- Test gaps: `ProjectTests.APortConflictIsVisibleEvenWhenNothingAnswers` is skipped (CI-only); `AlwaysAllowStoreTests.ClearRemovesEveryTool` failed once and passed on rerun (flaky).
- Spike B Claude Code check is blocked until unit H (Claude Code login is separate: `claude /login`).
