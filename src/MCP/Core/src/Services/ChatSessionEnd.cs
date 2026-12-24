using AiDevHelpers.MCP.Core.Tools;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>Called by the host when an MCP session ends, so that chat stops counting as active for worktree cleanup.</summary>
public static class ChatSessionEnd
{
    public static void Ended(string sessionId)
    {
        SourceControlTools.ForgetChat(sessionId);
        ActiveChats.Shared.End(sessionId);
    }
}

/// <summary>
/// The folders of the chats that are calling tools. A chat is one MCP session; it stops counting when its session ends or after it
/// has made no call for the idle time, and counts again with its next call.
/// </summary>
public sealed class ActiveChats : AiDevHelpers.Helpers.CodeIndexHelper.IActiveFolders, IDisposable
{
    private readonly TimeSpan _idle;
    private readonly TimeProvider _time;
    private readonly ITimer _timer;
    private readonly object _gate = new();
    private readonly Dictionary<string, (string Folder, DateTimeOffset Seen)> _sessions = new(StringComparer.Ordinal);
    private string[] _folders = [];

    public ActiveChats(TimeSpan idle, TimeProvider time)
    {
        _idle = idle;
        _time = time;
        _timer = time.CreateTimer(_ => Expire(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    /// <summary>The server's own list: the tool-call filter fills it and a session end empties it.</summary>
    public static ActiveChats Shared { get; } = new(TimeSpan.FromMinutes(30), TimeProvider.System);

    public event Action? Changed;

    public IReadOnlyCollection<string> Folders
    {
        get
        {
            lock (_gate)
                return _folders;
        }
    }

    /// <summary>A call from a session; one that names no folder is not a chat.</summary>
    public void Touch(string? sessionId, string? folder)
    {
        if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(folder))
            return;

        lock (_gate)
            _sessions[sessionId] = (folder, _time.GetUtcNow());

        Publish();
    }

    public void End(string sessionId)
    {
        lock (_gate)
            _sessions.Remove(sessionId);

        Publish();
    }

    /// <summary>Drops the chats that have been quiet for the idle time.</summary>
    public void Expire()
    {
        lock (_gate)
        {
            var oldest = _time.GetUtcNow() - _idle;
            foreach (var quiet in _sessions.Where(s => s.Value.Seen < oldest).Select(s => s.Key).ToList())
                _sessions.Remove(quiet);
        }

        Publish();
    }

    public void Dispose() => _timer.Dispose();

    private void Publish()
    {
        lock (_gate)
        {
            var now = _sessions.Values.Select(s => s.Folder).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (now.SequenceEqual(_folders, StringComparer.OrdinalIgnoreCase))
                return;

            _folders = now;
        }

        Changed?.Invoke();
    }
}
