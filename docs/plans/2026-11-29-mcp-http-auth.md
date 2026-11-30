# HTTP MCP auth: OAuth with tray approval

Parent: `docs/plans/2026-11-27-tray-consolidated.md` (spike B, decision 8). Decision 8 says there is no bearer token and the listener is loopback only. This plan adds OAuth so Claude Code (and other HTTP clients) can connect, and keeps loopback binding. It changes decision 8: record that in the consolidated plan when this lands.

## Why

- Claude Code starts sign-in only after `/mcp` returns 401 with `WWW-Authenticate: Bearer resource_metadata="..."`. It then runs OAuth on the user's machine. A static token or header does not start that flow.
- Sources: [Anthropic lazy-authentication docs](https://claude.com/docs/connectors/building/lazy-authentication), [MCP authorization spec 2025-11-25](https://modelcontextprotocol.io/specification/2025-11-25/basic/authorization).
- The Claude Code login failure seen on 2026-11-29 is Anthropic's own login, not this server. It is fixed with `claude /login`, not here.

## Design

The MCP.Http process (user session) becomes its own authorization server on loopback. The tray is the approver.

- `GET /.well-known/oauth-protected-resource` (RFC 9728): `resource` = `http://127.0.0.1:<port>/mcp` exactly as the client enters it; `authorization_servers` = `["http://127.0.0.1:<port>"]`; `bearer_methods_supported` = `["header"]`.
- `GET /.well-known/oauth-authorization-server` (RFC 8414): issuer, `authorization_endpoint`, `token_endpoint`, `registration_endpoint` (if DCR is used), `code_challenge_methods_supported` = `["S256"]`.
- `POST /register` (dynamic client registration) only if the spike shows Claude Code needs it. Store the client's name and redirect URIs.
- `GET /authorize`: validate client, redirect URI, PKCE `S256`, `state`. Send an approval request to the tray over the existing approval pipe (new request kind `client-connect`, showing client name and redirect URI). Tray answers Allow or Deny. Allow → one-time code (60 s, single use) → redirect to the client's `redirect_uri` with `code` and `state`. Deny or no tray → error redirect (fail closed).
- `POST /token`: `authorization_code` (verify PKCE verifier) and `refresh_token` grants. Access token: 32 random bytes, base64url, stored only as a SHA-256 hash. Access lifetime 1 hour; refresh token 30 days, rotated on every refresh.
- `/mcp`: no valid bearer → 401 with `WWW-Authenticate: Bearer resource_metadata="<url>"`. `/healthz` stays open (loopback, no secret). Host and Origin checks stay. No CORS.
- Storage: `%LOCALAPPDATA%\AiDevHelpers\mcp-http\clients.json`, written with DPAPI (CurrentUser). Holds client records and hashed tokens. Revoke removes a client's tokens.
- Dangerous tools keep the per-call tray confirmation (decision 7). Auth does not replace it.
- Stdio is unchanged.

Tray:
- Approval window (existing `ApprovalWindow`) shows the client name, redirect host and "Allow once" / "Deny" (no "always" for connections).
- New "Clients" list on the Status window: name, approved date, last used, Revoke. Strings in `Strings.resx`.

## Decisions (recommended, change if you disagree)

1. Approval is per connection grant: each new authorization asks once. Refresh does not ask again. Revoke asks again on the next connect.
2. Storage is DPAPI CurrentUser, not ProgramData: the token belongs to the logged-on user, and the process runs in that session.
3. Access 1 hour, refresh 30 days with rotation.
4. Scope: one scope, `mcp`.
5. Client registration: dynamic registration only if the spike shows Claude Code needs it; otherwise accept client ID metadata documents as its client identifier (the spike decides).

## Units (each: failing test first, red run recorded, then the code)

### Unit A: spike against Claude Code (before code)
- Add a throwaway endpoint that returns 401 with `resource_metadata`, plus minimal metadata. Confirm with `claude mcp add --transport http` and `/mcp` in a Claude Code session: which registration it uses (DCR, client ID metadata document or none), the redirect URI and port it uses, and the token request shape.
- Done-state: a written note in this plan with the observed requests. No production code.

### Unit B: token store
- `ClientTokenStore`: issue, verify (hash compare), refresh with rotation, revoke, expiry. DPAPI round trip.
- Tests: `IssuedTokenVerifies`, `TokenStoredAsHashOnly`, `ExpiredAccessRejected`, `RefreshRotatesAndOldRefreshFails`, `RevokeRemovesTokens`, `StoreFileIsDpapiProtected`.

### Unit C: PKCE and code store
- `AuthCodeStore`: single-use codes, 60 s expiry, S256 verifier check.
- Tests: `WrongVerifierRejected`, `CodeUsableOnce`, `CodeExpiresAfter60s`, `PlainMethodRejected`.

### Unit D: metadata documents
- Protected resource and authorization server metadata JSON, built from the configured port.
- Tests: `ResourceMatchesMcpUrlExactly`, `AuthorizationServerAdvertisesS256`, `ProtectedResourceListsAuthServer`.

### Unit E: /mcp bearer check
- Middleware: missing or bad token → 401 with `WWW-Authenticate` and `resource_metadata`; good token → pass through.
- Tests: `NoTokenGets401WithMetadataPointer`, `BadTokenGets401`, `ValidTokenReachesMcp`, `HealthzOpenWithoutToken`, `HostAndOriginStillChecked`.

### Unit F: approval over the pipe
- New `client-connect` request in the approval protocol (nonce and hash of client name and redirect URI, like tool approval). Tray prompt, deny on timeout (30 s), on a missing tray, or on any error.
- Tests: `DenyWhenTrayMissing`, `DenyOnTimeout`, `AllowIssuesCode`, `DenyRedirectsWithError`, `NonceMustMatch`.

### Unit G: tray Clients list
- Clients list with Revoke, last-used time, strings in `Strings.resx`. `string_scan`, `resx_check`, `localization_sync_check`.
- Tests: `RevokeRemovesClient`, `ListShowsLastUsed` (view model).

### Unit H: end-to-end (manual, recorded in the plan)
- `claude mcp remove spikeb-http`; `claude mcp add --transport http <name> http://127.0.0.1:5058/mcp`; `/mcp` in Claude Code → browser sign-in → tray prompt → Allow → tools list shows `ide_list_instances`. Revoke in tray → next call asks again.
- Screenshots in `docs/` only if the user asks.

## Risks

- Claude Code's registration method and callback port are not yet confirmed (unit A decides).
- A loopback authorization server with a tray prompt means any local process can ask for approval. The prompt shows the client name and must be read. This is the same trust level as the existing approval pipe.
- Clock and DPAPI failures: if `clients.json` cannot be read, all clients are signed out (fail closed).

## Status

- Plan written 2026-11-29. Not started. Waiting on the go-ahead to start unit A.
- Spike B Claude Code check is blocked until unit H (Claude Code login is separate: `claude /login`).
