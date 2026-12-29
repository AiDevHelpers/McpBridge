using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Services;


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

    public static IEnumerable<string> Names => ToolRegistry.Default.All.Select(tool => tool.Name);

    public static string? CategoryOf(string? toolName) => ToolRegistry.Default.Find(toolName)?.Category;

    public static bool IsDangerous(string? toolName) => ToolRegistry.Default.Find(toolName) is { Level: > DangerLevel.None };

    /// <summary>How many registered tools a category holds, for the tray's list.</summary>
    public static int CountIn(string category) => ToolRegistry.Default.All.Count(tool => tool.Category == category);
}

/// <summary>
/// The per-category modes. Only changes from the default (<see cref="ToolMode.Allow"/>) are stored. Pure: built from text, so it is tested
/// without a server. An unknown tool name, and any malformed input, is decided strictly (asks), never as allow.
/// </summary>
public sealed class ToolPolicy
{
    // A plugin id is dotted, so it never collides with a category. Its entry is kept even before the plugin registers: the parsed policy is cached.
    private static readonly Regex PluginId = new(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$", RegexOptions.CultureInvariant);

    // A plugin's own policy row.
    private static readonly Regex PluginItem = new(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+/[^/=;\s]+$", RegexOptions.CultureInvariant);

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
    public static bool TryParse(string json, out ToolPolicy? policy, out string? problem) => TryParse(json, ToolRegistry.Default, out policy, out problem);

    /// <summary>As <see cref="TryParse(string, out ToolPolicy?, out string?)"/>, but a registered plugin id also counts as a category.</summary>
    public static bool TryParse(string json, IToolRegistry registry, out ToolPolicy? policy, out string? problem)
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
                    if (!ToolCatalog.Categories.Contains(entry.Name, StringComparer.Ordinal) && !PluginId.IsMatch(entry.Name) && !PluginItem.IsMatch(entry.Name) && !registry.IsPluginId(entry.Name))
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

    /// <summary>The stricter of a mode and every row's mode, so a row can only tighten.</summary>
    public ToolMode Tighten(ToolMode mode, IEnumerable<PolicyGate> gates)
    {
        foreach (var gate in gates)
        {
            var row = _modes.GetValueOrDefault(gate.Key, gate.Default);
            mode = row > mode ? row : mode;
        }

        return mode;
    }

    /// <summary>What to do with a call to this tool. An unknown or null name asks.</summary>
    public PolicyDecision Decide(string? toolName) => Decide(toolName, ToolRegistry.Default);

    public PolicyDecision Decide(string? toolName, IToolRegistry registry)
    {
        var found = registry.Find(toolName);
        var category = found?.Category;
        if (category is null)
        {
            return PolicyDecision.Ask;
        }

        // A plugin tool runs only on an explicit entry: no entry, no file or an unreadable file is deny.
        var mode = Tighten(found!.IsPlugin ? _modes.GetValueOrDefault(category, ToolMode.Deny) : ModeOf(category), found.Gates);
        return mode switch
        {
            ToolMode.Deny => PolicyDecision.Refuse,
            ToolMode.Request => PolicyDecision.Ask,
            _ when found.ForceAsk => PolicyDecision.Ask,
            _ => _strict && found is { Level: > DangerLevel.None } ? PolicyDecision.Ask : PolicyDecision.Allow,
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
