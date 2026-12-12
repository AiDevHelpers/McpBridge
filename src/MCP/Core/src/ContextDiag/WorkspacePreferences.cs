using System.Text.Json;

namespace AiDevHelpers.MCP.Core.ContextDiag;

/// <summary>Per-workspace context preferences, stored in <c>.aidevhelpers/preferences.json</c>.</summary>
internal sealed class WorkspacePreferences
{
    /// <summary>Per-agent overrides keyed by agent family (for example Copilot or Continue).</summary>
    public Dictionary<string, AgentPreferences> Agents { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Preferences for one agent family. A null field means "not set": the context builder uses its default.</summary>
internal sealed class AgentPreferences
{
    /// <summary>True sends full file content instead of summaries, for agents that never ask for missing context.</summary>
    public bool? PreferFullFileContent { get; set; }

    /// <summary>Per-file token limit override. 0 means the adapter default.</summary>
    public int? MaxFileSizeTokens { get; set; }

    /// <summary>True splits files over the limit at logical boundaries instead of truncating them.</summary>
    public bool? SplitLargeFiles { get; set; }
}

/// <summary>Reads and writes <see cref="WorkspacePreferences"/> for a workspace root.</summary>
internal static class WorkspacePreferenceStore
{
    private const string FolderName = ".aidevhelpers";
    private const string FileName = "preferences.json";

    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string PathFor(string workspaceRoot) => Path.Combine(workspaceRoot, FolderName, FileName);

    /// <summary>Returns the stored preferences, or an empty set when the file is missing or unreadable.</summary>
    public static async Task<WorkspacePreferences> LoadAsync(string workspaceRoot, CancellationToken ct)
    {
        string path = PathFor(workspaceRoot);
        if (!File.Exists(path))
        {
            return new WorkspacePreferences();
        }

        try
        {
            string json = await File.ReadAllTextAsync(path, ct);
            return JsonSerializer.Deserialize<WorkspacePreferences>(json, ReadOptions) ?? new WorkspacePreferences();
        }
        catch (JsonException)
        {
            return new WorkspacePreferences();
        }
    }

    public static async Task SaveAsync(string workspaceRoot, WorkspacePreferences prefs, CancellationToken ct)
    {
        string path = PathFor(workspaceRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(prefs, WriteOptions), ct);
    }
}
