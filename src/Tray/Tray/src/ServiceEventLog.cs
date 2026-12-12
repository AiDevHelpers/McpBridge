using System.Diagnostics.Eventing.Reader;
using AiDevHelpers.Helpers.ConfigHelper;

namespace AiDevHelpers.Tray;

/// <summary>The Event Log lines the Logs page shows for the service. The Host writes them at Warning and above.</summary>
public interface IEventLogSource
{
    /// <summary>The newest <paramref name="maxLines"/> events, oldest first, one line each.</summary>
    IReadOnlyList<string> ReadRecent(int maxLines);
}

/// <summary>Reads the Application log for events from the AiDevHelpers source. Reading needs no admin rights.</summary>
public sealed class WindowsEventLogSource : IEventLogSource
{
    public const string SourceName = "AiDevHelpers";

    public IReadOnlyList<string> ReadRecent(int maxLines)
    {
        var lines = new List<string>();
        var query = new EventLogQuery("Application", PathType.LogName, $"*[System[Provider[@Name='{SourceName}']]]") { ReverseDirection = true };
        try
        {
            using var reader = new EventLogReader(query);
            for (var record = reader.ReadEvent(); record is not null && lines.Count < maxLines; record = reader.ReadEvent())
            {
                lines.Add(ServiceEventLog.FormatLine(
                    record.TimeCreated ?? DateTime.Now,
                    ServiceEventLog.Code(record.Level),
                    record.ProviderName ?? SourceName,
                    record.FormatDescription() ?? string.Empty));
            }
        }
        catch (EventLogException)
        {
            // No Application log or no access: the page shows the events it could read.
        }

        lines.Reverse();
        return lines;
    }
}

/// <summary>Turns one Event Log event into one line in the same shape as the file channels.</summary>
public static class ServiceEventLog
{
    private const int MaxMessageLength = 4096;

    public static string FormatLine(DateTime time, string code, string source, string message)
    {
        var escaped = message.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
        if (escaped.Length > MaxMessageLength)
        {
            escaped = escaped[..MaxMessageLength] + "[truncated]";
        }

        return $"{time:yyyy-MM-ddTHH:mm:ss.fff} {code} {source}: {ConfigRedactor.Redact(escaped)}";
    }

    /// <summary>The three-letter code for an Event Log level (1 Critical to 5 Verbose); anything else is NON.</summary>
    public static string Code(byte? level) => level switch
    {
        1 => "CRT",
        2 => "ERR",
        3 => "WRN",
        4 => "INF",
        5 => "DBG",
        _ => "NON",
    };
}
