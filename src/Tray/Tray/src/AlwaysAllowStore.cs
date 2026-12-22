using System.IO;
using System.Text.Json;

namespace AiDevHelpers.Tray;

/// <summary>
/// Tools the person chose "Always allow" for, kept per Windows user until cleared from the tray menu. A file that cannot be read
/// or parsed counts as empty, so a damaged file allows nothing.
/// </summary>
public sealed class AlwaysAllowStore
{
    private readonly string _path;
    private readonly object _lock = new();
    private static readonly TimeSpan SaveRetryBudget = TimeSpan.FromSeconds(10);
    private const int SaveRetryDelayMs = 50;

    public AlwaysAllowStore(string path) => _path = path;

    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiDevHelpers", "tray", "always-allow.json");

    /// <summary>True when a stored choice answers this request. A request about one thing (a subject) is always asked.</summary>
    public bool Covers(AiDevHelpers.MCP.Core.Services.ApprovalRequest request) =>
        request.Subject is null && Contains(request.ToolName);

    public bool Contains(string toolName)
    {
        lock (_lock)
        {
            return Load().Contains(toolName, StringComparer.OrdinalIgnoreCase);
        }
    }

    public void Add(string toolName)
    {
        lock (_lock)
        {
            var tools = Load();
            if (tools.Contains(toolName, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }

            tools.Add(toolName);
            Save(tools);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            Save([]);
        }
    }

    public IReadOnlyList<string> List()
    {
        lock (_lock)
        {
            return Load();
        }
    }

    public void Reset(string toolName)
    {
        lock (_lock)
        {
            var tools = Load();
            var kept = tools.Where(name => !string.Equals(name, toolName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (kept.Count != tools.Count)
            {
                Save(kept);
            }
        }
    }

    private List<string> Load()
    {
        try
        {
            var file = JsonSerializer.Deserialize<AlwaysAllowFile>(File.ReadAllText(_path));
            return file?.Tools?.Where(name => !string.IsNullOrWhiteSpace(name)).ToList() ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return [];
        }
    }

    private void Save(List<string> tools)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new AlwaysAllowFile { Tools = tools }, new JsonSerializerOptions { WriteIndented = true }));
        // Antivirus or the search indexer can hold the file for a moment; retry the replace rather than fail the choice.
        var deadline = DateTime.UtcNow + SaveRetryBudget;
        while (true)
        {
            try
            {
                File.Move(temp, _path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(SaveRetryDelayMs);
            }
        }
    }

    private sealed class AlwaysAllowFile
    {
        public List<string>? Tools { get; set; }
    }
}

