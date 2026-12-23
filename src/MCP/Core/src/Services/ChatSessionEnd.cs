using AiDevHelpers.MCP.Core.Tools;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>Called by the host when an MCP session ends, so that chat stops counting as active for worktree cleanup.</summary>
public static class ChatSessionEnd
{
    public static void Ended(string sessionId) => SourceControlTools.ForgetChat(sessionId);
}
