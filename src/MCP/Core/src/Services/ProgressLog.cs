using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>One progress entry for an instance: a heartbeat, or a project's build status while a long call runs.</summary>
public sealed record ProgressEntry(long Seq, string Name, string Json);

/// <summary>
/// Progress from long calls (heartbeats, per-project build status) kept per instance. It has its own sequence, apart from the
/// bridge events, so the two paging scopes do not interfere. Read by ide_read_events as the "progress" array.
/// </summary>
public static class ProgressLog
{
    /// <summary>Entries kept per instance; older ones are dropped.</summary>
    public const int Limit = 200;

    private static readonly object Lock = new();
    private static readonly Dictionary<int, List<ProgressEntry>> ByPid = new();
    private static readonly Dictionary<int, long> LastSeqByPid = new();

    /// <summary>Records one entry for the instance and returns its sequence number.</summary>
    public static long Add(int pid, string name, object? data)
    {
        var json = JsonSerializer.Serialize(data);
        lock (Lock)
        {
            var seq = LastSeqByPid.TryGetValue(pid, out var last) ? last + 1 : 1;
            LastSeqByPid[pid] = seq;
            if (!ByPid.TryGetValue(pid, out var list))
            {
                list = new List<ProgressEntry>();
                ByPid[pid] = list;
            }

            list.Add(new ProgressEntry(seq, name, json));
            if (list.Count > Limit)
            {
                list.RemoveAt(0);
            }

            return seq;
        }
    }

    /// <summary>Entries for the instance with a sequence number after <paramref name="sinceSeq"/>, oldest first.</summary>
    public static IReadOnlyList<ProgressEntry> Read(int pid, long sinceSeq)
    {
        lock (Lock)
        {
            return ByPid.TryGetValue(pid, out var list)
                ? list.Where(e => e.Seq > sinceSeq).ToList()
                : new List<ProgressEntry>();
        }
    }

    /// <summary>The latest sequence number for the instance, or 0 when none has been recorded.</summary>
    public static long LastSeq(int pid)
    {
        lock (Lock)
        {
            return LastSeqByPid.TryGetValue(pid, out var last) ? last : 0;
        }
    }
}

