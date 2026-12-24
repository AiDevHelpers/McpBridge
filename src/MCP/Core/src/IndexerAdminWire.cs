using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>One solution's place in the index, for the tray.</summary>
public sealed record IndexerSolutionStatus(string Solution, string Layer, int FilesIndexed, int FilesTotal, string State = "");

/// <summary>
/// What the background indexer of one MCP server process is doing. <see cref="Running"/> is false when the process has no roots
/// configured, so there is no indexer (the other fields are then empty).
/// </summary>
public sealed record IndexerStatus(
    int Pid,
    bool Running,
    bool Paused,
    IReadOnlyList<string> Roots,
    int Pending,
    string? Current,
    string? LastError,
    IReadOnlyList<IndexerSolutionStatus> Solutions);

/// <summary>
/// The indexer admin pipe: one JSON line per request and per reply, version 1, one pipe per MCP server process
/// (<c>AiDevHelpers.Indexer.&lt;user sid&gt;.&lt;pid&gt;</c>). The tray reads the status and pauses, resumes or re-indexes; the server holds
/// the indexer and answers. Anything it cannot read is refused (decodes to null).
/// </summary>
public static class IndexerAdminWire
{
    public const int Version = 1;
    public const string StatusKind = "indexer-status";
    public const string PauseKind = "indexer-pause";
    public const string ResumeKind = "indexer-resume";
    public const string ReindexKind = "indexer-reindex";
    public const string StatusReplyKind = "indexer-status-reply";
    public const string AckKind = "indexer-ack";
    public const string PipeNamePrefix = "AiDevHelpers.Indexer.";

    /// <summary>The prefix every indexer pipe of the signed-in user starts with.</summary>
    public static string UserPrefix() => PipeNamePrefix + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value + ".";

    public static string PipeNameForThisProcess() => UserPrefix() + Environment.ProcessId;

    public static string EncodeRequest(string kind, string? solution = null) =>
        solution is null ? JsonSerializer.Serialize(new { v = Version, kind }) : JsonSerializer.Serialize(new { v = Version, kind, solution });

    public static string EncodeStatusReply(IndexerStatus status) => JsonSerializer.Serialize(new
    {
        v = Version,
        kind = StatusReplyKind,
        pid = status.Pid,
        running = status.Running,
        paused = status.Paused,
        roots = status.Roots,
        pending = status.Pending,
        current = status.Current,
        lastError = status.LastError,
        solutions = status.Solutions.Select(s => new { solution = s.Solution, layer = s.Layer, filesIndexed = s.FilesIndexed, filesTotal = s.FilesTotal, state = s.State }),
    });

    public static string EncodeAck(bool ok, string? message = null) => JsonSerializer.Serialize(new { v = Version, kind = AckKind, ok, message });

    /// <summary>The kind of a request line, or null when it is not a version 1 request this format knows.</summary>
    public static string? KindOf(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.GetProperty("v").GetInt32() != Version)
            {
                return null;
            }

            var kind = root.GetProperty("kind").GetString();
            return kind is StatusKind or PauseKind or ResumeKind or ReindexKind ? kind : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The solution of a re-index request, or null.</summary>
    public static string? DecodeSolution(string line) => Read(line, ReindexKind, root => root.GetProperty("solution").GetString());

    public static IndexerStatus? DecodeStatusReply(string line) => Read(line, StatusReplyKind, root => new IndexerStatus(
        root.GetProperty("pid").GetInt32(),
        root.GetProperty("running").GetBoolean(),
        root.GetProperty("paused").GetBoolean(),
        root.GetProperty("roots").EnumerateArray().Select(r => r.GetString() ?? string.Empty).ToList(),
        root.GetProperty("pending").GetInt32(),
        root.GetProperty("current").GetString(),
        root.GetProperty("lastError").GetString(),
        root.GetProperty("solutions").EnumerateArray().Select(s => new IndexerSolutionStatus(
            s.GetProperty("solution").GetString() ?? string.Empty,
            s.GetProperty("layer").GetString() ?? string.Empty,
            s.GetProperty("filesIndexed").GetInt32(),
            s.GetProperty("filesTotal").GetInt32(),
            s.TryGetProperty("state", out var state) ? state.GetString() ?? string.Empty : string.Empty)).ToList()));

    /// <summary>The answer to a pause, resume or re-index request: true when it was done. Anything unreadable is false (fail closed).</summary>
    public static bool DecodeAck(string line) => Read(line, AckKind, root => root.GetProperty("ok").GetBoolean());

    private static T? Read<T>(string line, string kind, Func<JsonElement, T> build)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            return root.GetProperty("v").GetInt32() == Version && root.GetProperty("kind").GetString() == kind ? build(root) : default;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return default;
        }
    }
}
