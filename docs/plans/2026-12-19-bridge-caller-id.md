# Show which chat controls a VS instance
State: approved
Change: Review found the caller must be recorded before the health early return and stored in the instance record; the status write must marshal to the UI thread and be its own feed event; the envelope scope and per-MCP-session id were corrected; stale callers are cleared.
Change: Chat title source found: the host writes it to <claude projects>\<project>\<session id>\custom-title.json (field customTitle), and as custom-title lines in the session transcript. The MCP reads it for its own session.
Change: User decided: add an agent helper method that returns the caller's session id and title. For Claude, use the Claude implementation. For other agents, research the options with a Sonnet subagent before building them.

## Units

### Unit 1: Agent helper method for session id and title
Status: done. Committed 9390814 on feat/bridge-caller-id; merged into the AgentHelpers submodule's wip (ebb9fd2, pushed to origin/wip). Superproject pointer b7ad87ba, merged into wip as 2b74e740.
Method: AiDevHelpers.AgentHelpers.Anthropic.ClaudeSessionInfo.Get(string projectDir, string? sessionId = null) returns AgentSessionInfo? with shape record AgentSessionInfo(string SessionId, string? Title); null when no transcript. Title comes from <session id>/custom-title.json (customTitle), else the last custom-title line in <session id>.jsonl, else null.
Branch: feat/bridge-caller-id in external/AgentHelpers (from b1eef92, the detached HEAD the submodule is at)
Red run (dotnet test, Core.Tests): CS0103 "The name 'ClaudeSessionInfo' does not exist" x5, in VariantDetectionTests.cs lines 29, 44, 56, 67, 76. Tests: ClaudeSessionInfoTests in VariantDetectionTests.cs (newest session, explicit id, transcript fallback, no title, no transcript).
Planned shape: record AgentSessionInfo(string SessionId, string? Title) in Core/Models/CallerInfo.cs; static class ClaudeSessionInfo with Get(string projectDir, string? sessionId = null) in Anthropic/AnthropicAgentAdapter.cs.

Add one AiDevHelpers method that returns {sessionId, title} for the calling agent. Claude implementation: find the session folder under <claude projects>\<project> (newest transcript, or the id the helper is given) and read customTitle from its custom-title.json (host-written). Test first: the method returns the id and title for a known session folder. Stop and ask if the Claude id cannot be matched to the caller.

### Unit 2: Research the other agents (Sonnet, read-only)
Status: done (research only, session bcid-unit2, no files edited). Codex, Copilot and Continue need the caller's session id passed explicitly rather than guessed from the newest store entry; that is a per-agent setup change, not yet planned. Cursor stays unverified (low confidence).

Spawn one read-only Sonnet subagent (approved by the user for this research) to find how each other agent (Codex, Cursor, Copilot, etc.) exposes its session id and title. Report the method per agent. Edit nothing. Each agent that has a method gets its own unit later; the Claude unit does not wait for this.

### Unit 3: Per-session chat id and caller fields in the MCP client
Status: committed 4ee0dbb0 on claude/bridge-caller-id-u3-6-17881e (IdeHelpers c96d6a1); not merged into wip. Router adds a caller object; one id per MCP session. Gap: title and branch are null in production until AgentHelpers is bumped (see Notes). MCP Core suite not run.

Generate a random chat id per MCP session, not per process: the tray serves several clients (docs/plans/2026-11-27-tray-consolidated.md). Title and session id come from the agent helper method (unit 1). Add caller {id, title, worktree, branch} to the envelope built in external/IdeHelpers/.../IdeInstanceRouter.cs:177 and IdeBridgeClient.cs:79-87. Scope: VS only. Test first: a VS request carries all four fields.

### Unit 4: Record the caller in the bridge and instance record
Status: committed 29ba8e85 on claude/bridge-caller-id-u3-6-17881e (IdeHelpers 86f37ca); not merged into wip. Bridge records the caller before the health return; registry keeps it, shown while under 60 s old (cleared on read, not by timer).

Record the caller in BridgeServer.ReplyAsync before the health early return (src/Bridge/src/BridgeServer.cs:157-167, 204-213), so health and calls both record it. Store it on VsInstance and write it through InstanceRegistry.Write (InstanceRegistry.cs:28) on each call from the pipe thread. Return it from Health() and from ide_list_instances (IdeInstanceRouter.cs:137-144 reads registry files). Clear it after 60 s with no call. Test first: two calls from different sessions leave the second session's caller in both the health reply and the registry record.

### Unit 5: Show the caller in the status bar
Status: committed 7d6907f9 on claude/bridge-caller-id-u3-6-17881e; not merged into wip. Written, not built: BridgeHost.cs and BridgePackage.cs need the VS MSBuild. Needs a VS build and check.

Add a CallerSeen event on BridgeHost (BridgeHost.cs:114-118 publishes only feed events), wired in BridgePackage.cs:66-69. Marshal the write to the UI thread following RunOnUiThread (BridgePackage.cs:87-97); StatusbarTextSink.SetText (StatusbarTextSink.cs:18-21) throws off the UI thread. Do not overwrite a frozen error or a build failure (FeedStatusWriter.cs:23-41): show the caller only when the feed is idle, or in a separate slot. Test first: a CallerSeen event on an idle feed writes caller text; on a frozen feed it does not.

### Unit 6: Verify in the real IDEs
Status: blocked. Needs the bridge build installed into the VS instances, which the user has to approve in session bcid-units3-6 (its own chat), and the AgentHelpers package bump (which needs a publish approval). Not run.

Run two chats against one Insiders instance. Check that ide_list_instances and the status bar name the chat that made the last call, and that the caller clears after the chat stops. Record the result in the plan.

## Notes

- Open decision: MCP Core gets `ClaudeSessionInfo` by bumping the AgentHelpers NuGet package (chosen). Publishing that package needs the user's own yes; no published version contains the type yet.
- Until the bump, title and branch are null in production; only the session id path works.
- Unit 3 to 5 branch `claude/bridge-caller-id-u3-6-17881e` is not merged into wip. Its plan copy conflicted with wip's on this file; this version is the reconciled one.
- Unit 5 is not built; unit 6 has not run.
