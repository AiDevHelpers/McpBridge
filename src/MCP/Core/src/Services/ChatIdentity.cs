using System.Text;
using AiDevHelpers.AgentHelpers.Anthropic;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>The chat a request came from: the client's session id and its working folder, as the stdio shim sent them.</summary>
public sealed record ChatRequestInfo(string SessionId, string Folder);

/// <summary>
/// The chat behind the current request. One HTTP server serves every chat, so it cannot know a chat from its own process; the shim
/// names it in headers, and the value flows with the request. It is used only to show who is calling.
/// </summary>
public static class ChatRequest
{
    public const string SessionHeader = "X-AiDev-Chat";
    public const string FolderHeader = "X-AiDev-Folder";

    private static readonly AsyncLocal<ChatRequestInfo?> Value = new();

    public static ChatRequestInfo? Current
    {
        get => Value.Value;
        set => Value.Value = value;
    }

    private static readonly AsyncLocal<string?> Folder = new();

    /// <summary>The folder the current request names, with or without a chat id.</summary>
    public static string? CurrentFolder
    {
        get => Folder.Value;
        set => Folder.Value = value;
    }

    /// <summary>Null unless the session is a GUID and the folder (base64 UTF-8) is a full path.</summary>
    public static ChatRequestInfo? FromHeaders(string? session, string? folder) =>
        Guid.TryParseExact(session, "D", out _) && FolderFromHeader(folder) is { } path ? new ChatRequestInfo(session!, path) : null;

    /// <summary>Null unless the header is a base64 UTF-8 full local path.</summary>
    public static string? FolderFromHeader(string? folder)
    {
        if (string.IsNullOrEmpty(folder) || folder.Length > 2000)
        {
            return null;
        }

        try
        {
            var path = Encoding.UTF8.GetString(Convert.FromBase64String(folder));
            return Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal) ? path : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>What can be read about a chat from its folder and Claude's transcript folder.</summary>
public static class ChatFacts
{
    /// <summary>The branch checked out in the repo at <paramref name="root"/>, following a worktree's .git file; null when detached or unreadable.</summary>
    public static string? Branch(string root)
    {
        try
        {
            var git = Path.Combine(root, ".git");
            if (File.Exists(git) && File.ReadAllText(git).Trim() is var pointer && pointer.StartsWith("gitdir: ", StringComparison.Ordinal))
            {
                git = Path.GetFullPath(pointer["gitdir: ".Length..], root);
            }

            var head = File.ReadAllText(Path.Combine(git, "HEAD")).Trim();
            const string Ref = "ref: refs/heads/";
            return head.StartsWith(Ref, StringComparison.Ordinal) ? head[Ref.Length..] : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Claude's transcript folder for a working folder: every character that is not a letter or digit becomes '-'.</summary>
    public static string ProjectDirectory(string folder, string home) =>
        Path.Combine(home, ".claude", "projects", string.Concat(folder.TrimEnd('\\', '/').Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')));

    /// <summary>The title the person or the host gave the chat, or null.</summary>
    public static string? Title(string folder, string sessionId, string home)
    {
        try
        {
            return ClaudeSessionInfo.Get(ProjectDirectory(folder, home), sessionId)?.Title;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
