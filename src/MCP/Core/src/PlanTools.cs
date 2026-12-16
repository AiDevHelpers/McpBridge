using System.ComponentModel;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Helpers.ModelServerHelper;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Plan documents under docs/plans: create one with its units, read it back, and set a unit's status.</summary>
[ToolCategory("planning")]
[McpServerToolType]
internal sealed class PlanTools(IOptions<CodeWorkOptions> codeWork, IOptions<ModelServerOptions> models)
{
    private const int ReviewTimeoutSeconds = 120;

    private static readonly Lazy<ModelServerGenerator> SharedGenerator = new(() => ModelServerGenerator.CreateDefault());

    /// <summary>Test seam: replaces the shared generator used by review.</summary>
    internal static Func<ModelServerGenerator>? GeneratorFactory { get; set; }

    private static ModelServerGenerator Generator() => GeneratorFactory?.Invoke() ?? SharedGenerator.Value;

    [McpServerTool]
    [DangerousTool(DangerLevel.Low)]
    [Description("Plan documents in docs/plans of a repo. action: create (writes a new plan with units, all pending; refuses an existing name), read (returns the plan's units and statuses), review (runs the review of one unit on the difficult model: a router type gets the model's findings, a chat type gets a handoff prompt, and the calling AI then sends its findings back in findings to record them), set_status (sets one unit's status: pending, in progress, done or held; in progress is refused until the unit has a review). Name is a lowercase slug and becomes docs/plans/<name>.md. Units is a JSON array of {title, body}; unit numbers start at 1.")]
    public async Task<string> Plan(
        [Description("Repo root")] string root,
        [Description("create, read or set_status")] string action,
        [Description("Plan name: lowercase letters, digits and hyphens, e.g. 2026-12-15-repo-management")] string name,
        [Description("Plan title (create)")] string? title = null,
        [Description("Units as a JSON array of {title, body} (create)")] string? units = null,
        [Description("Unit number, from 1 (set_status)")] int unit = 0,
        [Description("New status for the unit (set_status): pending, in progress, done or held")] string? status = null,
        [Description("The calling AI's review findings for a chat-type difficult model (review)")] string? findings = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return action switch
            {
                "create" => PlanDocument.Create(root, name, title, units),
                "read" => PlanDocument.Read(root, name),
                "set_status" => PlanDocument.SetStatus(root, name, unit, status),
                "review" => await Review(root, name, unit, findings, cancellationToken),
                _ => Json(new { ok = false, error = Strings.Format("PlanUnknownAction", action) }),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    private async Task<string> Review(string root, string name, int unit, string? findings, CancellationToken ct)
    {
        if (!PlanDocument.TryLoad(root, name, out var path, out var text, out var error))
        {
            return PlanDocument.Fail(error);
        }

        var unitTitle = PlanDocument.UnitTitle(text, unit);
        if (unitTitle is null)
        {
            return PlanDocument.Fail(Strings.Format("PlanUnitMissing", unit));
        }

        var typeName = codeWork.Value.DifficultModelType;
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return PlanDocument.Fail(Strings.Get("PlanReviewNoModelType"));
        }

        var route = ModelRouter.Resolve(typeName, models.Value.ToRoutes());
        if (!route.Ok)
        {
            return PlanDocument.Fail(route.Error!);
        }

        var reviewPrompt = new SettingsResolver(SettingsLocations.Global(), SettingsLocations.Repo(root)).ReviewPrompt();
        var promptHash = PromptHash(reviewPrompt);
        var request = Strings.Format("PlanReviewRequest", reviewPrompt, unit, unitTitle, text);

        if (route.Target == ModelRouter.ChatTarget)
        {
            if (string.IsNullOrWhiteSpace(findings))
            {
                return Json(new { ok = true, handoff = true, unit, modelType = typeName, model = route.Model, promptHash, prompt = Strings.Format("HandoffPrompt", route.Model, request) });
            }

            return Record(path, unit, route.Model!, promptHash, findings);
        }

        var reply = await Generator().GenerateAsync(route.Model!, request, null, ReviewTimeoutSeconds, ct);
        if (!reply.Ok || string.IsNullOrWhiteSpace(reply.Text))
        {
            return PlanDocument.Fail(reply.Error ?? Strings.Get("PlanReviewEmpty"));
        }

        return Record(path, unit, route.Model!, promptHash, reply.Text);
    }

    private static string Record(string path, int unit, string model, string promptHash, string findings)
    {
        var error = PlanDocument.WriteReview(path, unit, model, promptHash, findings);
        return error is null ? Json(new { ok = true, unit, model, promptHash, recorded = true }) : PlanDocument.Fail(error);
    }

    private static string PromptHash(string prompt) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(prompt)))[..12].ToLowerInvariant();

    internal static string Json(object value) => JsonSerializer.Serialize(value);
}

/// <summary>The plan file format and its reads and writes. Paths are fixed under docs/plans; the name is checked before any path is built.</summary>
internal static class PlanDocument
{
    private static readonly Regex NamePattern = new("^[a-z0-9][a-z0-9-]{0,80}$", RegexOptions.CultureInvariant);
    private static readonly string[] Statuses = ["pending", "in progress", "done", "held"];
    private static readonly Regex UnitHeader = new(@"^### Unit (\d+): (.*)$", RegexOptions.CultureInvariant);

    internal static string Create(string root, string name, string? title, string? unitsJson)
    {
        if (!Valid(name, out var error))
        {
            return Fail(error);
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return Fail(Strings.Get("PlanNeedsTitle"));
        }

        var units = ParseUnits(unitsJson, out var unitError);
        if (units is null)
        {
            return Fail(unitError);
        }

        var path = PathFor(root, name);
        if (File.Exists(path))
        {
            return Fail(Strings.Format("PlanExists", name));
        }

        var text = new System.Text.StringBuilder();
        text.Append("# ").Append(title.Trim()).Append("\n\n## Units\n");
        for (var i = 0; i < units.Count; i++)
        {
            text.Append("\n### Unit ").Append(i + 1).Append(": ").Append(units[i].Title.Trim()).Append("\n")
                .Append("Status: pending\n");
            if (!string.IsNullOrWhiteSpace(units[i].Body))
            {
                text.Append('\n').Append(units[i].Body.Trim()).Append('\n');
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.ToString());
        return PlanTools.Json(new { ok = true, path, units = units.Count });
    }

    internal static string Read(string root, string name)
    {
        if (!Valid(name, out var error))
        {
            return Fail(error);
        }

        var path = PathFor(root, name);
        if (!File.Exists(path))
        {
            return Fail(Strings.Format("PlanNotFound", name, path));
        }

        var listed = new List<object>();
        var lines = File.ReadAllLines(path);
        for (var i = 0; i < lines.Length; i++)
        {
            var header = UnitHeader.Match(lines[i]);
            if (!header.Success)
            {
                continue;
            }

            var statusLine = i + 1 < lines.Length && lines[i + 1].StartsWith("Status: ", StringComparison.Ordinal) ? lines[i + 1] : "Status: ";
            listed.Add(new { number = int.Parse(header.Groups[1].Value), title = header.Groups[2].Value, status = statusLine["Status: ".Length..] });
        }

        return PlanTools.Json(new { ok = true, path, title = TitleOf(lines), units = listed });
    }

    internal static string SetStatus(string root, string name, int unit, string? status)
    {
        if (!Valid(name, out var error))
        {
            return Fail(error);
        }

        if (status is null || !Statuses.Contains(status))
        {
            return Fail(Strings.Format("PlanStatusInvalid", string.Join(", ", Statuses)));
        }

        var path = PathFor(root, name);
        if (!File.Exists(path))
        {
            return Fail(Strings.Format("PlanNotFound", name, path));
        }

        var lines = File.ReadAllLines(path).ToList();
        var index = lines.FindIndex(line => UnitHeader.Match(line) is { Success: true } m && int.Parse(m.Groups[1].Value) == unit);
        if (index < 0 || index + 1 >= lines.Count || !lines[index + 1].StartsWith("Status: ", StringComparison.Ordinal))
        {
            return Fail(Strings.Format("PlanUnitMissing", unit));
        }

        if (status == "in progress" && !(index + 2 < lines.Count && lines[index + 2].StartsWith("Review: ", StringComparison.Ordinal)))
        {
            return Fail(Strings.Format("PlanReviewMissing", unit));
        }

        lines[index + 1] = "Status: " + status;
        File.WriteAllLines(path, lines);
        return PlanTools.Json(new { ok = true, path, unit, status });
    }

    internal static bool TryLoad(string root, string name, out string path, out string text, out string error)
    {
        path = string.Empty;
        text = string.Empty;
        if (!Valid(name, out error))
        {
            return false;
        }

        path = PathFor(root, name);
        if (!File.Exists(path))
        {
            error = Strings.Format("PlanNotFound", name, path);
            return false;
        }

        text = File.ReadAllText(path);
        return true;
    }

    internal static string? UnitTitle(string text, int unit)
    {
        foreach (var line in text.Split('\n'))
        {
            var header = UnitHeader.Match(line.TrimEnd('\r'));
            if (header.Success && int.Parse(header.Groups[1].Value) == unit)
            {
                return header.Groups[2].Value;
            }
        }

        return null;
    }

    /// <summary>Writes the unit's Review line and its findings (one line) directly under the Status line; replaces an earlier review.</summary>
    internal static string? WriteReview(string path, int unit, string model, string promptHash, string findings)
    {
        var lines = File.ReadAllLines(path).ToList();
        var index = lines.FindIndex(line => UnitHeader.Match(line) is { Success: true } m && int.Parse(m.Groups[1].Value) == unit);
        if (index < 0 || index + 1 >= lines.Count || !lines[index + 1].StartsWith("Status: ", StringComparison.Ordinal))
        {
            return Strings.Format("PlanUnitMissing", unit);
        }

        if (index + 2 < lines.Count && lines[index + 2].StartsWith("Review: ", StringComparison.Ordinal))
        {
            lines.RemoveRange(index + 2, Math.Min(2, lines.Count - index - 2));
        }

        var body = string.Join(' ', findings.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        lines.InsertRange(index + 2, [$"Review: model={model} prompt={promptHash}", body]);
        File.WriteAllLines(path, lines);
        return null;
    }

    private static string TitleOf(string[] lines) =>
        lines.FirstOrDefault(line => line.StartsWith("# ", StringComparison.Ordinal))?[2..] ?? string.Empty;

    private static bool Valid(string name, out string error)
    {
        if (!NamePattern.IsMatch(name ?? string.Empty))
        {
            error = Strings.Get("PlanNameInvalid");
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static string PathFor(string root, string name) =>
        Path.Combine(Path.GetFullPath(root), "docs", "plans", name + ".md");

    private static List<(string Title, string Body)>? ParseUnits(string? json, out string error)
    {
        error = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(json ?? "[]");
            var list = new List<(string Title, string Body)>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var title = item.TryGetProperty("title", out var t) ? t.GetString() : null;
                if (string.IsNullOrWhiteSpace(title))
                {
                    error = Strings.Get("PlanUnitNeedsTitle");
                    return null;
                }

                var body = item.TryGetProperty("body", out var b) ? b.GetString() ?? string.Empty : string.Empty;
                list.Add((title, body));
            }

            if (list.Count == 0)
            {
                error = Strings.Get("PlanNeedsUnit");
                return null;
            }

            return list;
        }
        catch (JsonException)
        {
            error = Strings.Get("PlanUnitsFormat");
            return null;
        }
    }

    internal static string Fail(string error) => PlanTools.Json(new { ok = false, error });
}