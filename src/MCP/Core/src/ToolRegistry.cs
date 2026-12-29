using System.Reflection;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>What the host knows about one tool: its name as the client calls it, the policy category, the danger level and the mode it starts in.</summary>
public sealed record ToolDescriptor(string Name, string Category, DangerLevel Level, ToolMode DefaultMode, bool IsPlugin = false, bool ForceAsk = false)
{
    /// <summary>The plugin's own policy rows that also govern this tool.</summary>
    public IReadOnlyList<PolicyGate> Gates { get; init; } = [];
}

/// <summary>A policy row a plugin adds: its key in the policy file (<c>plugin.id/item</c>) and the mode while the file has none.</summary>
public sealed record PolicyGate(string Key, ToolMode Default);

/// <summary>The single source of tool facts. The catalogs, the classification, the policy parser and the call filter all read it.</summary>
public interface IToolRegistry
{
    /// <summary>The descriptor for a tool name, or null for a name nobody registered.</summary>
    ToolDescriptor? Find(string? name);

    IReadOnlyCollection<ToolDescriptor> All { get; }

    /// <summary>True when <paramref name="id"/> names a plugin that registered tools, so a policy file may use it as a category.</summary>
    bool IsPluginId(string id);
}

public enum RegistrationResult
{
    Registered,
    RejectedBuiltInName,
    RejectedDuplicateName,
}

/// <summary>
/// Built from the tool types by reflection (the name is the explicit <c>[McpServerTool(Name)]</c> or the method name in snake_case, which a test
/// pins to the SDK's own name). A tool with no category or with neither <see cref="SafeToolAttribute"/> nor <see cref="DangerousToolAttribute"/>
/// stops the build: a tool is never registered without an explicit descriptor.
/// </summary>
public sealed class ToolRegistry : IToolRegistry
{
    private readonly object gate = new();
    private Dictionary<string, ToolDescriptor> tools;
    private HashSet<string> pluginIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> builtIn;

    public ToolRegistry(IEnumerable<ToolDescriptor> descriptors)
    {
        // A repeated name is a bug (see Duplicates); here the last one wins.
        var list = descriptors.ToList();
        tools = new Dictionary<string, ToolDescriptor>(StringComparer.Ordinal);
        foreach (var descriptor in list)
        {
            tools[descriptor.Name] = descriptor;
        }

        Duplicates = [.. list.GroupBy(d => d.Name, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).Order(StringComparer.Ordinal)];
        builtIn = [.. tools.Where(t => !t.Value.IsPlugin).Select(t => t.Key)];
    }

    /// <summary>Tool names that more than one method declares. A test keeps it empty.</summary>
    public IReadOnlyList<string> Duplicates { get; }

    /// <summary>The registry of the core assembly's tools, plus whatever plugins register on it.</summary>
    public static ToolRegistry Default { get; } = new(Scan(typeof(ToolRegistry).Assembly.GetTypes()));

    public IReadOnlyCollection<ToolDescriptor> All => tools.Values;

    public ToolDescriptor? Find(string? name) => name is not null && tools.TryGetValue(name, out var descriptor) ? descriptor : null;

    public bool IsPluginId(string id) => pluginIds.Contains(id);

    /// <summary>What became of each plugin folder, for the help tool.</summary>
    public IReadOnlyList<PluginStatus> Plugins { get; set; } = [];

    /// <summary>Registers a plugin's tools under its id as their category. A built-in name or another plugin's name is refused; nothing is added then.</summary>
    public RegistrationResult Register(string pluginId, IEnumerable<ToolDescriptor> descriptors)
    {
        var incoming = descriptors.Select(d => d with { Category = pluginId, IsPlugin = true }).ToList();
        lock (gate)
        {
            if (incoming.Any(d => builtIn.Contains(d.Name)))
            {
                return RegistrationResult.RejectedBuiltInName;
            }

            if (incoming.Any(d => tools.ContainsKey(d.Name)))
            {
                return RegistrationResult.RejectedDuplicateName;
            }

            var next = new Dictionary<string, ToolDescriptor>(tools, StringComparer.Ordinal);
            foreach (var descriptor in incoming)
            {
                next[descriptor.Name] = descriptor;
            }

            tools = next;
            pluginIds = new HashSet<string>(pluginIds, StringComparer.Ordinal) { pluginId };
        }

        return RegistrationResult.Registered;
    }

    /// <summary>Takes a plugin's tools out again, when it is unloaded.</summary>
    public void Unregister(string pluginId)
    {
        lock (gate)
        {
            tools = tools.Where(t => !(t.Value.IsPlugin && t.Value.Category == pluginId)).ToDictionary(StringComparer.Ordinal);
            pluginIds = new HashSet<string>(pluginIds.Where(id => id != pluginId), StringComparer.Ordinal);
        }
    }

    public static IReadOnlyList<ToolDescriptor> Scan(IEnumerable<Type> types)
    {
        var result = new List<ToolDescriptor>();
        foreach (var type in types.Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>(false) is not null))
        {
            var typeCategory = type.GetCustomAttribute<ToolCategoryAttribute>(false)?.Name;
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            {
                var attribute = method.GetCustomAttribute<McpServerToolAttribute>(false);
                if (attribute is null)
                {
                    continue;
                }

                var name = attribute.Name ?? Regex.Replace(method.Name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant();
                var category = method.GetCustomAttribute<ToolCategoryAttribute>(false)?.Name ?? typeCategory
                    ?? throw new InvalidOperationException(Strings.Format("ToolNoCategory", name, type.Name, method.Name));
                var danger = method.GetCustomAttribute<DangerousToolAttribute>(false);
                if (danger is null && method.GetCustomAttribute<SafeToolAttribute>(false) is null)
                {
                    throw new InvalidOperationException(Strings.Format("ToolNoDangerMarker", name, type.Name, method.Name));
                }

                result.Add(new ToolDescriptor(name, category, danger?.Level ?? DangerLevel.None, ToolMode.Allow));
            }
        }

        return result;
    }
}
