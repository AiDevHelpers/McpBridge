using System.Text.Json;
using System.Text.RegularExpressions;
using AiDevHelpers.Helpers.ModelServerHelper;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>Category of a planned WSL action. Anything that mutates the distro is gated behind confirm.</summary>
internal enum WslActionKind
{
    RunCommand,
    AptInstall,
    AptUpdate,
    AptUpgrade,
    Build,
    Unknown,
}

/// <summary>A WSL action the local model proposed for a plain-language request, with a safety verdict.</summary>
internal sealed record WslActionPlan(
    WslActionKind Kind,
    string Command,
    IReadOnlyList<string> Packages,
    string Explanation,
    bool RequiresConfirmation,
    string? Warning = null)
{
    public static WslActionPlan Unknown(string reason) => new(WslActionKind.Unknown, "", [], reason, false);
}

/// <summary>
/// Turns a plain-language WSL request into a plan through the local model (SimpleModelServer router). Parsing is
/// defensive: a malformed reply becomes <see cref="WslActionKind.Unknown"/>, never an invented command. It proposes
/// only; nothing here runs a command.
/// </summary>
internal static class WslActionPlanner
{
    // Backstop: even if the model says needsConfirmation=false, these verbs force confirmation.
    private static readonly Regex MutatingCommand = new(
        @"\b(rm|rmdir|mkfs|dd|shred|apt|apt-get|dpkg|pip|npm|snap|systemctl|mv|chmod|chown|sudo|tee|truncate)\b|>>|(?<!\d)>(?!\d)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Fence = new(@"^```\w*\n?|\n?```$", RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static async Task<WslActionPlan> PlanAsync(
        ModelServerClient client, string request, string? osHint, CancellationToken ct)
    {
        string? model;
        try
        {
            model = await client.PickModelAsync(ct);
        }
        catch (HttpRequestException)
        {
            return WslActionPlan.Unknown(Strings.Get("WslPlanUnreachable"));
        }

        if (model is null)
        {
            return WslActionPlan.Unknown(Strings.Get("WslPlanNoModel"));
        }

        string osClause = string.IsNullOrWhiteSpace(osHint) ? "" : $" running {osHint}";
        string system = Strings.Get("WslPlannerSystemPrompt").Replace("[OS]", osClause, StringComparison.Ordinal);

        string raw;
        try
        {
            raw = await client.GenerateAsync(model, system, $"Request: {request}", ct);
        }
        catch (HttpRequestException)
        {
            return WslActionPlan.Unknown(Strings.Get("WslPlanUnreachable"));
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return WslActionPlan.Unknown(Strings.Get("WslPlanUnreachable"));
        }

        return Parse(raw) ?? WslActionPlan.Unknown(Strings.Get("WslPlanUnparseable"));
    }

    /// <summary>Parses the model's JSON reply. Returns null when no usable object is present.</summary>
    internal static WslActionPlan? Parse(string raw)
    {
        string json = Fence.Replace(raw.Trim(), "").Trim();
        int start = json.IndexOf('{', StringComparison.Ordinal);
        int end = json.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return null;
        }

        RawPlan? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<RawPlan>(json[start..(end + 1)], JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        if (parsed is null)
        {
            return null;
        }

        WslActionKind kind = (parsed.Action ?? "unknown").Trim().ToUpperInvariant() switch
        {
            "RUN" => WslActionKind.RunCommand,
            "APT-INSTALL" or "APT_INSTALL" or "INSTALL" => WslActionKind.AptInstall,
            "APT-UPDATE" or "APT_UPDATE" or "UPDATE" => WslActionKind.AptUpdate,
            "APT-UPGRADE" or "APT_UPGRADE" or "UPGRADE" => WslActionKind.AptUpgrade,
            "BUILD" => WslActionKind.Build,
            _ => WslActionKind.Unknown,
        };

        string command = (parsed.Command ?? "").Trim();
        List<string> packages = parsed.Packages?.Where(p => !string.IsNullOrWhiteSpace(p)).ToList() ?? [];

        if (kind == WslActionKind.Unknown && command.Length == 0 && packages.Count == 0)
        {
            return WslActionPlan.Unknown(
                string.IsNullOrWhiteSpace(parsed.Explanation) ? Strings.Get("WslPlanCannotTranslate") : parsed.Explanation);
        }

        // Confirmation is the union of the model's verdict, the category (apt always mutates) and the verb backstop.
        bool mutatingByCategory = kind is WslActionKind.AptInstall or WslActionKind.AptUpdate or WslActionKind.AptUpgrade;
        bool looksMutating = command.Length > 0 && MutatingCommand.IsMatch(command);
        bool requiresConfirmation = parsed.NeedsConfirmation || mutatingByCategory || looksMutating;

        string? warning = looksMutating && !parsed.NeedsConfirmation ? Strings.Get("WslPlanModifiesWarning") : null;

        return new WslActionPlan(
            kind,
            command,
            packages,
            string.IsNullOrWhiteSpace(parsed.Explanation) ? Strings.Get("WslPlanNoExplanation") : parsed.Explanation.Trim(),
            requiresConfirmation,
            warning);
    }

    private sealed class RawPlan
    {
        public string? Action { get; set; }
        public string? Command { get; set; }
        public List<string>? Packages { get; set; }
        public string? Explanation { get; set; }
        public bool NeedsConfirmation { get; set; }
    }
}

