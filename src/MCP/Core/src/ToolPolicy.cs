using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>What the server does with a category's tools. Set server-wide in the policy file, not per client.</summary>
public enum ToolMode
{
    /// <summary>The tool runs; a dangerous one still follows the workspace-root scope rule and the code-execution rule.</summary>
    Allow,

    /// <summary>Every call asks the person on the tray, even inside the workspace roots.</summary>
    Request,

    /// <summary>The tools are hidden and a call is refused.</summary>
    Deny,
}

/// <summary>The policy's answer for one call. <see cref="Allow"/> means "no policy objection": the existing scope rule still applies.</summary>
public enum PolicyDecision
{
    Allow,
    Ask,
    Refuse,
}

/// <summary>
/// The tools the server registers, with the category each belongs to (the method's <see cref="ToolCategoryAttribute"/>, else the class's).
/// A tool's name is its method name in snake_case, as in <see cref="ToolClassification"/>.
/// </summary>
public static class ToolCatalog
{
    /// <summary>Every category name. A policy file may only name these.</summary>
    public static readonly IReadOnlyList<string> Categories =
    [
        "ide-read", "ide-edit", "ide-debug", "code-index", "semantic-index", "planning", "token-economy", "code-work", "files", "git", "build-test", "process-exec",
        "containers-wsl", "install-setup", "config", "models", "diagnostics", "localization-lint", "server-control", "timers", "other",
    ];

    /// <summary>The category that is always allowed, so a paused server can be resumed (see <see cref="ServerControlGate.AlwaysAllowed"/>).</summary>
    public const string NotDeniable = "server-control";

    private static readonly Lazy<IReadOnlyDictionary<string, (string Category, bool Dangerous)>> Tools = new(Build, isThreadSafe: true);

    public static IEnumerable<string> Names => Tools.Value.Keys;

    public static string? CategoryOf(string? toolName) =>
        toolName is not null && Tools.Value.TryGetValue(toolName, out var tool) ? tool.Category : null;

    public static bool IsDangerous(string? toolName) =>
        toolName is not null && Tools.Value.TryGetValue(toolName, out var tool) && tool.Dangerous;

    /// <summary>How many registered tools a category holds, for the tray's list.</summary>
    public static int CountIn(string category) => Tools.Value.Values.Count(tool => tool.Category == category);

    private static IReadOnlyDictionary<string, (string, bool)> Build()
    {
        var tools = new Dictionary<string, (string, bool)>(StringComparer.Ordinal);
        foreach (var type in typeof(ToolCatalog).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>(false) is not null))
        {
            var typeCategory = type.GetCustomAttribute<ToolCategoryAttribute>(false)?.Name;
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            {
                var tool = method.GetCustomAttribute<McpServerToolAttribute>(false);
                if (tool is null)
                {
                    continue;
                }

                var category = method.GetCustomAttribute<ToolCategoryAttribute>(false)?.Name ?? typeCategory;
                if (category is null)
                {
                    continue;
                }

                var name = tool.Name ?? Regex.Replace(method.Name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant();
                tools[name] = (category, method.GetCustomAttribute<DangerousToolAttribute>(false) is not null);
            }
        }

        return tools;
    }
}

/// <summary>
/// The per-category modes. Only changes from the default (<see cref="ToolMode.Allow"/>) are stored. Pure: built from text, so it is tested
/// without a server. An unknown tool name, and any malformed input, is decided strictly (asks), never as allow.
/// </summary>
public sealed class ToolPolicy
{
    private readonly IReadOnlyDictionary<string, ToolMode> _modes;
    private readonly bool _strict;

    private ToolPolicy(IReadOnlyDictionary<string, ToolMode> modes, bool strict)
    {
        _modes = modes;
        _strict = strict;
    }

    /// <summary>Every category is allow. This is today's behaviour.</summary>
    public static ToolPolicy Defaults { get; } = new(new Dictionary<string, ToolMode>(), strict: false);

    /// <summary>For an unreadable policy file with no earlier good policy: every dangerous tool asks, the rest are allowed.</summary>
    public static ToolPolicy Strict { get; } = new(new Dictionary<string, ToolMode>(), strict: true);

    /// <summary>
    /// Reads <c>{"categories": {"name": "allow|request|deny"}}</c>. An unknown category is ignored and reported in <paramref name="problem"/>;
    /// an unknown mode counts as request. Returns false for anything that is not that shape.
    /// </summary>
    public static bool TryParse(string json, out ToolPolicy? policy, out string? problem)
    {
        policy = null;
        problem = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                problem = Strings.Get("PolicyNotObject");
                return false;
            }

            var modes = new Dictionary<string, ToolMode>(StringComparer.Ordinal);
            var ignored = new List<string>();
            if (doc.RootElement.TryGetProperty("categories", out var categories))
            {
                if (categories.ValueKind != JsonValueKind.Object)
                {
                    problem = Strings.Get("PolicyCategoriesNotObject");
                    return false;
                }

                foreach (var entry in categories.EnumerateObject())
                {
                    if (!ToolCatalog.Categories.Contains(entry.Name, StringComparer.Ordinal))
                    {
                        ignored.Add(entry.Name);
                        continue;
                    }

                    modes[entry.Name] = ParseMode(entry.Value);
                }
            }

            policy = new ToolPolicy(modes, strict: false);
            problem = ignored.Count == 0 ? null : Strings.Format("PolicyUnknownCategories", string.Join(", ", ignored));
            return true;
        }
        catch (JsonException ex)
        {
            problem = Strings.Format("PolicyParseFailed", ex.Message);
            return false;
        }
    }

    private static ToolMode ParseMode(JsonElement value) =>
        value.ValueKind == JsonValueKind.String
            ? value.GetString() switch
            {
                "allow" => ToolMode.Allow,
                "deny" => ToolMode.Deny,
                _ => ToolMode.Request,
            }
            : ToolMode.Request;

    /// <summary>The categories that are not at the default, with their mode. Empty for <see cref="Defaults"/> and <see cref="Strict"/>.</summary>
    public IReadOnlyDictionary<string, ToolMode> Modes => _modes;

    /// <summary>True for <see cref="Strict"/>: the file could not be read and no earlier policy exists.</summary>
    public bool IsStrict => _strict;

    /// <summary>The mode of a category. <c>server-control</c> is always allow.</summary>
    public ToolMode ModeOf(string category) =>
        category == ToolCatalog.NotDeniable ? ToolMode.Allow : _modes.GetValueOrDefault(category, ToolMode.Allow);

    /// <summary>What to do with a call to this tool. An unknown or null name asks.</summary>
    public PolicyDecision Decide(string? toolName)
    {
        var category = ToolCatalog.CategoryOf(toolName);
        if (category is null)
        {
            return PolicyDecision.Ask;
        }

        return ModeOf(category) switch
        {
            ToolMode.Deny => PolicyDecision.Refuse,
            ToolMode.Request => PolicyDecision.Ask,
            _ => _strict && ToolCatalog.IsDangerous(toolName) ? PolicyDecision.Ask : PolicyDecision.Allow,
        };
    }

    /// <summary>True when the tool's category is deny, so <c>tools/list</c> leaves it out.</summary>
    public bool IsDenied(string? toolName) => Decide(toolName) == PolicyDecision.Refuse;
}

/// <summary>
/// Reads the policy file and keeps it current. The file is checked by length and write time before each use, so a change reaches the next
/// call. A file that is missing means defaults. A file that cannot be read or parsed keeps the last good policy; with none, it is strict.
/// </summary>
public sealed class ToolPolicyStore
{
    private readonly string _path;
    private readonly object _lock = new();
    private ToolPolicy? _current;
    private (long Length, DateTime Written)? _seen;

    public ToolPolicyStore(string path) => _path = path;

    /// <summary>The default location, beside the other server settings. The tray writes it elevated; the server only reads it.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "mcp-http", "policy", "policy.json");

    /// <summary>The last problem found reading the file, or null. Shown in the tray.</summary>
    public string? LastProblem { get; private set; }

    public ToolPolicy Current()
    {
        lock (_lock)
        {
            FileInfo info;
            try
            {
                info = new FileInfo(_path);
                if (!info.Exists)
                {
                    _seen = null;
                    LastProblem = null;
                    return _current = ToolPolicy.Defaults;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return _current ?? Fail(Strings.Format("PolicyUnreadable", ex.Message));
            }

            var stamp = (info.Length, info.LastWriteTimeUtc);
            if (_current is not null && _seen == stamp)
            {
                return _current;
            }

            try
            {
                var text = File.ReadAllText(_path);
                if (ToolPolicy.TryParse(text, out var policy, out var problem))
                {
                    _seen = stamp;
                    LastProblem = problem;
                    return _current = policy!;
                }

                _seen = stamp;
                return _current is not null && !ReferenceEquals(_current, ToolPolicy.Strict) ? Keep(problem) : Fail(problem);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The writer holds the file. Do not remember the stamp, so the next call tries again.
                return _current is not null && !ReferenceEquals(_current, ToolPolicy.Strict) ? Keep(Strings.Format("PolicyLocked", ex.Message)) : Fail(Strings.Format("PolicyLocked", ex.Message));
            }
        }
    }

    /// <summary>What the server loaded, for <c>/healthz</c>: the modes not at the default, any problem reading the file, and whether it is strict.</summary>
    public PolicyStatus Status()
    {
        var policy = Current();
        return new PolicyStatus(
            policy.Modes.ToDictionary(entry => entry.Key, entry => entry.Value.ToString().ToLowerInvariant(), StringComparer.Ordinal),
            LastProblem,
            policy.IsStrict);
    }

    private ToolPolicy Keep(string? problem)
    {
        LastProblem = problem;
        return _current!;
    }

    private ToolPolicy Fail(string? problem)
    {
        LastProblem = problem;
        return _current = ToolPolicy.Strict;
    }
}

/// <summary>The policy as the server loaded it. The tray reads it from <c>/healthz</c> to show whether an Apply took effect.</summary>
public sealed record PolicyStatus(IReadOnlyDictionary<string, string> Modes, string? Problem, bool Strict);
