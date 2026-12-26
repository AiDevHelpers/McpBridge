using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using AiDevHelpers.MCP.Core.Services;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>One UI-delay row from a Visual Studio activity log.</summary>
internal sealed record UiDelayEntry(string Time, string Type, string Description);

/// <summary>Reads the entries Visual Studio writes to its activity log with source UIDelayNotifications.</summary>
internal static class UiDelayLog
{
    /// <summary>Returns the newest <paramref name="maxEntries"/> UI-delay rows, oldest first. Throws XmlException on malformed XML.</summary>
    public static IReadOnlyList<UiDelayEntry> Parse(string xml, int maxEntries)
    {
        var doc = XDocument.Parse(xml);
        var rows = doc.Descendants("entry")
            .Where(e => string.Equals((string?)e.Element("source"), "UIDelayNotifications", StringComparison.Ordinal))
            .Select(e => new UiDelayEntry(
                (string?)e.Element("time") ?? string.Empty,
                (string?)e.Element("type") ?? string.Empty,
                (string?)e.Element("description") ?? string.Empty))
            .ToList();
        return rows.Skip(Math.Max(0, rows.Count - maxEntries)).ToList();
    }
}

/// <summary>Visual Studio health for the AiDevHelpers IDE Bridge: devenv processes and the newest UI-delay entries. Read-only.</summary>
[ToolCategory("diagnostics")]
[McpServerToolType]
internal sealed class VsUiDelayTools
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description(
        "Report Visual Studio health for the AiDevHelpers IDE Bridge: running devenv processes and whether each one responds, " +
        "plus the newest UI-delay entries (with the extension blamed) from the newest Visual Studio activity log. " +
        "Activity logging needs Visual Studio started with /log. Read-only.")]
    public string VsUiDelays(
        [Description("How many of the newest UI-delay entries to return (1 to 200, default 20)")] int maxEntries = 20)
    {
        if (maxEntries < 1 || maxEntries > 200)
        {
            return JsonSerializer.Serialize(new { ok = false, error = Strings.Get("VsUiDelayMaxEntriesRange") }, Json);
        }

        var processes = ReadProcesses();
        var log = ReadNewestLog(maxEntries);
        return JsonSerializer.Serialize(new { ok = true, processes, log }, Json);
    }

    private static object[] ReadProcesses()
    {
        var rows = new List<object>();
        foreach (var process in Process.GetProcessesByName("devenv"))
        {
            using (process)
            {
                try
                {
                    rows.Add(new { pid = process.Id, responding = process.Responding });
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    rows.Add(new { pid = process.Id, responding = (bool?)null, error = ex.Message });
                }
            }
        }

        return rows.ToArray();
    }

    private static object? ReadNewestLog(int maxEntries)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "VisualStudio");
        if (!Directory.Exists(root))
        {
            return null;
        }

        var newest = new DirectoryInfo(root)
            .EnumerateFiles("ActivityLog.xml", SearchOption.AllDirectories)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();
        if (newest is null)
        {
            return null;
        }

        try
        {
            // Visual Studio keeps this file open while it runs, so read it shared.
            using var stream = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var entries = UiDelayLog.Parse(reader.ReadToEnd(), maxEntries);
            return new { path = newest.FullName, lastWriteUtc = newest.LastWriteTimeUtc, uiDelayEntries = entries };
        }
        catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
        {
            return new { path = newest.FullName, lastWriteUtc = newest.LastWriteTimeUtc, error = ex.Message };
        }
    }
}
