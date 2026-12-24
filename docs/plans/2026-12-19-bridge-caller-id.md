# Show which chat controls a VS instance

> Update 2026-12-23: MCP Core now builds AgentHelpers from source, and the shim sends each chat's session id and folder, so title, worktree and branch are per chat. Unit 6 (two-chat live check) needs the new server installed. Whether Claude gives the shim CLAUDE_CODE_SESSION_ID is not yet verified (see the shim log line "chat id").
State: approved
Change: Review found the caller must be recorded before the health early return and stored in the instance record; the status write must marshal to the UI thread and be its own feed event; the envelope scope and per-MCP-session id were corrected; stale callers are cleared.
Change: Chat title source found: the host writes it to <claude projects>\<project>\<session id>\custom-title.json (field customTitle), and as custom-title lines in the session transcript. The MCP reads it for its own session.
Change: User decided: add an agent helper method that returns the caller's session id and title. For Claude, use the Claude implementation. For other agents, research the options with a Sonnet subagent before building them.

## Units

### Unit 1: Agent helper method for session id and title
Status: done (green: Core.Tests and the full AgentHelpers run pass; committed 9390814 on feat/bridge-caller-id in external/AgentHelpers; not yet merged into a local wip there, which does not exist in the submodule)
Method: AiDevHelpers.AgentHelpers.Anthropic.ClaudeSessionInfo.Get(string projectDir, string? sessionId = null) returns AgentSessionInfo? with shape record AgentSessionInfo(string SessionId, string? Title); null when no transcript. Title comes from <session id>/custom-title.json (customTitle), else the last custom-title line in <session id>.jsonl, else null.
Branch: feat/bridge-caller-id in external/AgentHelpers (from b1eef92, the detached HEAD the submodule is at)
Red run (dotnet test, Core.Tests): CS0103 "The name 'ClaudeSessionInfo' does not exist" x5, in VariantDetectionTests.cs lines 29, 44, 56, 67, 76. Tests: ClaudeSessionInfoTests in VariantDetectionTests.cs (newest session, explicit id, transcript fallback, no title, no transcript).
Planned shape: record AgentSessionInfo(string SessionId, string? Title) in Core/Models/CallerInfo.cs; static class ClaudeSessionInfo with Get(string projectDir, string? sessionId = null) in Anthropic/AnthropicAgentAdapter.cs.

Add one AiDevHelpers method that returns {sessionId, title} for the calling agent. Claude implementation: find the session folder under <claude projects>\<project> (newest transcript, or the id the helper is given) and read customTitle from its custom-title.json (host-written). Test first: the method returns the id and title for a known session folder. Stop and ask if the Claude id cannot be matched to the caller.

### Unit 2: Research the other agents (Sonnet, read-only)
Status: pending

Spawn one read-only Sonnet subagent (approved by the user for this research) to find how each other agent (Codex, Cursor, Copilot, etc.) exposes its session id and title. Report the method per agent. Edit nothing. Each agent that has a method gets its own unit later; the Claude unit does not wait for this.

### Unit 3: Per-session chat id and caller fields in the MCP client
Status: partly done: the envelope and per-session id are green (IdeHelpers Core tests and MCP Core tests pass; IdeHelpers commit c96d6a1 on claude/bridge-caller-id-u3-6-17881e; superproject commit on claude/bridge-caller-id-u3-6-17881e). Open: title and branch are not yet supplied (the MCP Core project takes AgentHelpers as a NuGet package that lacks ClaudeSessionInfo; see the report). Red run: IdeHelpers Core.Tests failed to compile (CS0246 'CallerInfo', CS0117 'BuildRequestLine', later renamed ChatCaller); MCP Core.Tests failed to compile (CS0246 'CallerInfo', CS1739 no 'caller' parameter on IdeInstanceBridge).

Generate a random chat id per MCP session, not per process: the tray serves several clients (docs/plans/2026-11-27-tray-consolidated.md). Title and session id come from the agent helper method (unit 1). Add caller {id, title, worktree, branch} to the envelope built in external/IdeHelpers/.../IdeInstanceRouter.cs:177 and IdeBridgeClient.cs:79-87. Scope: VS only. Test first: a VS request carries all four fields.

### Unit 4: Record the caller in the bridge and instance record
Status: done (green: Bridge tests 65/65 incl. Health_ReportsTheCallerOfTheLastCall; IdeHelpers Core tests; MCP Core tests). Red run: Bridge.Tests failed the health assertion (no "id":"chat-b" in the health reply); IdeHelpers Core.Tests failed to compile (VsInstance has no Caller, ChatCaller has no SeenUtc, CallerRecency missing). Clear: no timer; a caller older than 60 s is dropped on read by CallerRecency, so the registry keeps the last caller but ide_list_instances and health do not show it. BridgeHost.cs wiring (CallerSeen, the registry writes) was edited by hand after the VS bridge refused the edit; it is not built here (Vs2026 installer needs the VS MSBuild).

Record the caller in BridgeServer.ReplyAsync before the health early return (src/Bridge/src/BridgeServer.cs:157-167, 204-213), so health and calls both record it. Store it on VsInstance and write it through InstanceRegistry.Write (InstanceRegistry.cs:28) on each call from the pipe thread. Return it from Health() and from ide_list_instances (IdeInstanceRouter.cs:137-144 reads registry files). Clear it after 60 s with no call. Test first: two calls from different sessions leave the second session's caller in both the health reply and the registry record.

### Unit 5: Show the caller in the status bar
Status: partly done (green: Vs2026 Core tests incl. ShowCaller_OnAnIdleFeed and ShowCaller_OnAFrozenFeed; Bridge tests). Red run: Vs2026 Core.Tests failed to compile (CS1061 'ShowCaller' on FeedStatusWriter, twice). Built as: FeedStatusWriter.ShowCaller writes only when the feed is not frozen; BridgeHost.CallerSeen (raised on the pipe thread) feeds BridgePackage.OnCallerSeen, which marshals to the UI thread with JoinableTaskFactory. NOT built here: the Installer project (VSSDK, needs the VS MSBuild); BridgePackage.cs was checked by reading only. The caller text is set on each call; the next feed event overwrites it.

Add a CallerSeen event on BridgeHost (BridgeHost.cs:114-118 publishes only feed events), wired in BridgePackage.cs:66-69. Marshal the write to the UI thread following RunOnUiThread (BridgePackage.cs:87-97); StatusbarTextSink.SetText (StatusbarTextSink.cs:18-21) throws off the UI thread. Do not overwrite a frozen error or a build failure (FeedStatusWriter.cs:23-41): show the caller only when the feed is idle, or in a separate slot. Test first: a CallerSeen event on an idle feed writes caller text; on a frozen feed it does not.

### Unit 6: Verify in the real IDEs
Status: not run: blocked on the user. The check needs the bridge build installed into a running VS instance (an install that changes the system, so it needs the user's yes), and two Claude chats driven by hand. The running VS instance for this worktree (pid 39152) did not answer the bridge during units 3 to 5, so it runs no bridge build from this branch.

Run two chats against one Insiders instance. Check that ide_list_instances and the status bar name the chat that made the last call, and that the caller clears after the chat stops. Record the result in the plan.

> Live check 2026-12-23: one chat verified through Visual Studio (session id, title, worktree, branch recorded in vs-instances; cleared after 60 s idle). The second-chat switch and the status bar text are not verified: no call from a second chat reached the server.
