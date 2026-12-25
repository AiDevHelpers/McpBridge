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
internal sealed class PlanTools(IOptions<CodeWorkOptions> codeWork, IOptions<ModelServerOptions> models, IOptions<PlanOptions> planOptions)
{
    private const int ReviewTimeoutSeconds = 120;

    private static readonly Lazy<ModelServerGenerator> SharedGenerator = new(() => ModelServerGenerator.CreateDefault());

    /// <summary>Test seam: replaces the shared generator used by review.</summary>
    internal static Func<ModelServerGenerator>? GeneratorFactory { get; set; }

    private static ModelServerGenerator Generator() => GeneratorFactory?.Invoke() ?? SharedGenerator.Value;

    [McpServerTool(ReadOnly = false, Destructive = true)]
    [SafeTool]
    [Description("Plan documents in docs/plans of a repo. action: create (writes a new plan with units, all pending; refuses an existing name), read (returns the plan's units and statuses), approve (draft to approved), next (the first unit not done, with its body and the orchestrator model that runs each unit: orchestrator {modelType, model}, or orchestratorError when the orchestrator type cannot run a unit), revise (replaces the units not done, keeps the done ones, and records the reason as a Change line; not after done or archived), archive (moves a done plan to docs/plans/archived), implement (approved to implementing; writes docs/plans/implement-<name>.md with each unit as steps, each ending with a merge step; needs the worktree path and branch the calling AI created; returns the orchestrator model that runs each unit too), review (runs the review of one unit on the difficult model: a router type gets the model's findings, a chat type gets a handoff prompt, and the calling AI then sends its findings back in findings to record them), consult (asks the difficult model a question about one unit: a router type returns the model's answer, a chat type returns a handoff prompt; the plan does not change), set_status (sets one unit's status: pending, in progress, done or held; in progress is refused until the unit has a review; questions true or false stores or clears a Questions line for the unit). Name is a lowercase slug and becomes docs/plans/<name>.md. Units is a JSON array of {title, body}; unit numbers start at 1.")]
    public async Task<string> Plan(
        [Description("Repo root")] string root,
        [Description("Every action: create, read, approve, next, revise, archive, implement, review, consult or set_status")] string action,
        [Description("Plan name: lowercase letters, digits and hyphens, e.g. 2026-12-15-repo-management")] string name,
        [Description("Plan title (create)")] string? title = null,
        [Description("Units as a JSON array of {title, body} (create, revise)")] string? units = null,
        [Description("Unit number, from 1 (review, consult and set_status)")] int unit = 0,
        [Description("New status for the unit (set_status): pending, in progress, done or held")] string? status = null,
        [Description("The calling AI's review findings for a chat-type difficult model (review)")] string? findings = null,
        [Description("Why the plan changes (revise): kept in a Change line")] string? reason = null,
        [Description("Worktree path the calling AI created for the plan (implement)")] string? worktree = null,
        [Description("Branch of that worktree (implement)")] string? branch = null,
        [Description("Commit that finished a unit (set_status done)")] string? commit = null,
        [Description("Set true when a clarifying question was asked in the unit, false to clear it (set_status)")] bool? questions = null,
        [Description("The stuck orchestrator's question, with what it tried (consult)")] string? question = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return action switch
            {
                "create" => PlanDocument.Create(root, name, title, units),
                "read" => PlanDocument.Read(root, name),
                "set_status" => PlanDocument.SetStatus(root, name, unit, status, commit, questions),
                "implement" => Implement(root, name, worktree, branch),
                "review" => await Review(root, name, unit, findings, cancellationToken),
                "consult" => await Consult(root, name, unit, question, cancellationToken),
                "approve" => PlanDocument.Approve(root, name),
                "next" => NextUnit(root, name),
                "revise" => PlanDocument.Revise(root, name, units, reason),
                "archive" => PlanDocument.Archive(root, name),
                _ => Json(new { ok = false, error = Strings.Format("PlanUnknownAction", action) }),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return Json(new { ok = false, error = ex.Message });
        }
    }

    /// <summary>The model that runs each unit: the orchestrator type must resolve to a chat target. Error when it cannot.</summary>
    private (string? ModelType, string? Model, string? Error) Orchestrator()
    {
        var typeName = planOptions.Value.OrchestratorModelType;
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return (null, null, Strings.Get("PlanOrchestratorNotSet"));
        }

        var route = ModelRouter.Resolve(typeName, models.Value.ToRoutes());
        if (!route.Ok)
        {
            return (null, null, route.Error);
        }

        if (route.Target != ModelRouter.ChatTarget)
        {
            return (null, null, Strings.Format("PlanOrchestratorNotChat", typeName));
        }

        return (typeName, route.Model, null);
    }

    /// <summary>The difficult model route for review and consult. An unset type is an error, as is an unresolved one.</summary>
    private RouteChoice DifficultRoute()
    {
        var typeName = codeWork.Value.DifficultModelType;
        return string.IsNullOrWhiteSpace(typeName)
            ? new RouteChoice(false, null, null, Strings.Get("PlanReviewNoModelType"))
            : ModelRouter.Resolve(typeName, models.Value.ToRoutes());
    }

    private string NextUnit(string root, string name)
    {
        var orchestrator = Orchestrator();
        return PlanDocument.Next(root, name, orchestrator.ModelType, orchestrator.Model, orchestrator.Error);
    }

    /// <summary>Resolves the orchestrator before anything is written, so a bad type leaves the plan and the steps file alone.</summary>
    private string Implement(string root, string name, string? worktree, string? branch)
    {
        var orchestrator = Orchestrator();
        if (orchestrator.Error is not null)
        {
            return PlanDocument.Fail(orchestrator.Error);
        }

        return PlanDocument.Implement(root, name, worktree, branch, orchestrator.ModelType!, orchestrator.Model!);
    }

    private async Task<string> Consult(string root, string name, int unit, string? question, CancellationToken ct)
    {
        if (!PlanDocument.TryLoad(root, name, out _, out var text, out var error))
        {
            return PlanDocument.Fail(error);
        }

        var unitTitle = PlanDocument.UnitTitle(text, unit);
        if (unitTitle is null)
        {
            return PlanDocument.Fail(Strings.Format("PlanUnitMissing", unit));
        }

        if (string.IsNullOrWhiteSpace(question))
        {
            return PlanDocument.Fail(Strings.Get("PlanConsultNeedsQuestion"));
        }

        var typeName = codeWork.Value.DifficultModelType;
        var route = DifficultRoute();
        if (!route.Ok)
        {
            return PlanDocument.Fail(route.Error!);
        }

        var lines = text.Replace("\r\n", "\n").Split('\n');
        var unitBody = PlanDocument.UnitBody(lines, PlanDocument.UnitIndex(lines, unit));
        var request = Strings.Format("PlanConsultRequest", unit, unitTitle, unitBody, question.Trim());

        if (route.Target == ModelRouter.ChatTarget)
        {
            return Json(new { ok = true, handoff = true, unit, modelType = typeName, model = route.Model, prompt = Strings.Format("HandoffPrompt", route.Model, request) });
        }

        var reply = await Generator().GenerateAsync(route.Model!, request, null, ReviewTimeoutSeconds, ct);
        if (!reply.Ok)
        {
            return PlanDocument.Fail(reply.Error ?? Strings.Get("PlanConsultEmpty"));
        }

        if (string.IsNullOrWhiteSpace(reply.Text))
        {
            return PlanDocument.Fail(Strings.Get("PlanConsultEmpty"));
        }

        return Json(new { ok = true, unit, modelType = typeName, model = route.Model, answer = reply.Text });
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
        var route = DifficultRoute();
        if (!route.Ok)
        {
            return PlanDocument.Fail(route.Error!);
        }

        var reviewPrompt = new SettingsResolver(SettingsLocations.Global(), SettingsLocations.Repo(root)).ReviewPrompt();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var promptHash = PlanDocument.ReviewHash(reviewPrompt, lines, PlanDocument.UnitIndex(lines, unit));
        var unitBody = PlanDocument.UnitBody(lines, PlanDocument.UnitIndex(lines, unit));
        var requestTemplate = new SettingsResolver(SettingsLocations.Global(), SettingsLocations.Repo(root)).ReviewRequestTemplate();
        var request = string.Format(requestTemplate, reviewPrompt, unit, unitTitle, unitBody);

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
        text.Append("# ").Append(title.Trim()).Append("\nState: draft\n\n## Units\n");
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
            listed.Add(new { number = int.Parse(header.Groups[1].Value), title = header.Groups[2].Value, status = statusLine["Status: ".Length..], questions = QuestionsOn(lines, i) });
        }

        return PlanTools.Json(new { ok = true, path, title = TitleOf(lines), units = listed });
    }

    internal static string SetStatus(string root, string name, int unit, string? status, string? commit = null, bool? questions = null)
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

        if (status == "in progress" && !ReviewIsCurrent(root, lines, index))
        {
            return Fail(Strings.Format("PlanReviewMissing", unit));
        }

        lines[index + 1] = "Status: " + status;
        if (!string.IsNullOrWhiteSpace(commit))
        {
            var at = Math.Min(index + 2, lines.Count);
            if (at < lines.Count && lines[at].StartsWith("Review: ", StringComparison.Ordinal))
            {
                at = Math.Min(at + 2, lines.Count);
            }

            if (at < lines.Count && lines[at].StartsWith("Commit: ", StringComparison.Ordinal))
            {
                lines[at] = "Commit: " + commit.Trim();
            }
            else
            {
                lines.Insert(at, "Commit: " + commit.Trim());
            }
        }

        if (questions is not null)
        {
            var existing = -1;
            var blockEnd = StatusBlockEnd(lines, index);
            for (var j = index + 2; j < blockEnd; j++)
            {
                if (lines[j].StartsWith("Questions: ", StringComparison.Ordinal))
                {
                    existing = j;
                    break;
                }
            }

            if (questions == true)
            {
                if (existing >= 0)
                {
                    lines[existing] = "Questions: yes";
                }
                else
                {
                    lines.Insert(blockEnd, "Questions: yes");
                }
            }
            else if (existing >= 0)
            {
                lines.RemoveAt(existing);
            }
        }

        File.WriteAllLines(path, lines);
        if (AllDone(lines))
        {
            SetState(path, "done");
        }
        return PlanTools.Json(new { ok = true, path, unit, status });
    }

    private const string StatePrefix = "State: ";
    private const string ChangePrefix = "Change: ";

    internal static string Implement(string root, string name, string? worktree, string? branch, string modelType, string model)
    {
        if (!TryLoad(root, name, out var path, out var text, out var error))
        {
            return Fail(error);
        }

        var state = StateOf(text);
        if (state is not ("approved" or "implementing"))
        {
            return Fail(Strings.Format("PlanStateRefused", "implement", state));
        }

        if (string.IsNullOrWhiteSpace(worktree))
        {
            return Fail(Strings.Get("PlanImplementNeedsWorktree"));
        }

        if (string.IsNullOrWhiteSpace(branch))
        {
            return Fail(Strings.Get("PlanImplementNeedsBranch"));
        }

        var stepsName = "implement-" + name;
        var stepsPath = Path.Combine(Path.GetDirectoryName(path)!, stepsName + ".md");
        if (File.Exists(stepsPath))
        {
            return Fail(Strings.Format("PlanExists", stepsName));
        }

        var lines = Lines(text);
        var units = UnitsOf(lines);
        var output = new System.Text.StringBuilder();
        output.Append("# Implement: ").Append(TitleOf(lines)).Append('\n')
            .Append("Plan: docs/plans/").Append(name).Append(".md\n")
            .Append("Worktree: ").Append(worktree.Trim()).Append('\n')
            .Append("Branch: ").Append(branch.Trim()).Append('\n');
        foreach (var unit in units)
        {
            output.Append("\n## Unit ").Append(unit.Number).Append(": ").Append(unit.Title).Append("\n\n")
                .Append(Strings.Get("PlanStepRed")).Append('\n')
                .Append(Strings.Get("PlanStepImplement")).Append('\n')
                .Append(Strings.Get("PlanStepVerify")).Append('\n')
                .Append(Strings.Get("PlanStepCommit")).Append('\n')
                .Append(Strings.Get("PlanStepMerge")).Append('\n');
            if (unit.Body.Length > 0)
            {
                output.Append('\n').Append(unit.Body).Append('\n');
            }
        }

        File.WriteAllText(stepsPath, output.ToString());

        var planLines = File.ReadAllLines(path).ToList();
        UpsertHeader(planLines, StatePrefix, "implementing");
        UpsertHeader(planLines, "Worktree: ", worktree.Trim());
        UpsertHeader(planLines, "Branch: ", branch.Trim());
        File.WriteAllLines(path, planLines);
        return PlanTools.Json(new { ok = true, path = stepsPath, plan = path, units = units.Count, state = "implementing", orchestrator = new { modelType, model } });
    }

    private static void UpsertHeader(List<string> lines, string prefix, string value)
    {
        var line = prefix + value;
        var index = lines.FindIndex(existing => existing.StartsWith(prefix, StringComparison.Ordinal));
        if (index >= 0)
        {
            lines[index] = line;
            return;
        }

        var anchor = lines.FindLastIndex(existing => existing.StartsWith(StatePrefix, StringComparison.Ordinal) || existing.StartsWith(ChangePrefix, StringComparison.Ordinal));
        if (anchor < 0)
        {
            anchor = lines.FindIndex(existing => existing.StartsWith("# ", StringComparison.Ordinal));
        }

        lines.Insert(anchor + 1, line);
    }

    private static List<(int Number, string Title, string Status, string Body)> UnitsOf(string[] lines)
    {
        var units = new List<(int Number, string Title, string Status, string Body)>();
        for (var i = 0; i < lines.Length; i++)
        {
            var header = UnitHeader.Match(lines[i]);
            if (!header.Success)
            {
                continue;
            }

            var body = new List<string>();
            var skipNext = false;
            for (var j = i + 1; j < lines.Length && !IsSectionEnd(lines[j]); j++)
            {
                if (skipNext)
                {
                    skipNext = false;
                    continue;
                }

                if (lines[j].StartsWith("Review: ", StringComparison.Ordinal))
                {
                    skipNext = true;
                    continue;
                }

                if (!IsMeta(lines[j]))
                {
                    body.Add(lines[j]);
                }
            }

            units.Add((int.Parse(header.Groups[1].Value), header.Groups[2].Value, StatusAt(lines, i), string.Join('\n', body).Trim()));
        }

        return units;
    }

    internal static string Approve(string root, string name)
    {
        if (!TryLoad(root, name, out var path, out var text, out var error))
        {
            return Fail(error);
        }

        var state = StateOf(text);
        if (state != "draft")
        {
            return Fail(Strings.Format("PlanStateRefused", "approve", state));
        }

        SetState(path, "approved");
        return PlanTools.Json(new { ok = true, path, state = "approved" });
    }

    internal static string Next(string root, string name, string? orchestratorModelType, string? orchestratorModel, string? orchestratorError)
    {
        if (!TryLoad(root, name, out var path, out var text, out var error))
        {
            return Fail(error);
        }

        var lines = Lines(text);
        for (var i = 0; i < lines.Length; i++)
        {
            var header = UnitHeader.Match(lines[i]);
            if (!header.Success)
            {
                continue;
            }

            var status = StatusAt(lines, i);
            if (status is "done" or "held")
            {
                continue;
            }

            var body = new List<string>();
            var skipNext = false;
            for (var j = i + 1; j < lines.Length && !IsSectionEnd(lines[j]); j++)
            {
                if (skipNext)
                {
                    skipNext = false;
                    continue;
                }

                if (lines[j].StartsWith("Review: ", StringComparison.Ordinal))
                {
                    skipNext = true;
                    continue;
                }

                if (!IsMeta(lines[j]))
                {
                    body.Add(lines[j]);
                }
            }

            return PlanTools.Json(new
            {
                ok = true,
                path,
                number = int.Parse(header.Groups[1].Value),
                title = header.Groups[2].Value,
                status,
                body = string.Join('\n', body).Trim(),
                orchestrator = orchestratorModelType is null ? (object?)null : new { modelType = orchestratorModelType, model = orchestratorModel },
                orchestratorError,
            });
        }

        return PlanTools.Json(new { ok = true, path, complete = true });
    }

    internal static string Revise(string root, string name, string? unitsJson, string? reason)
    {
        if (!TryLoad(root, name, out var path, out var text, out var error))
        {
            return Fail(error);
        }

        var state = StateOf(text);
        if (state is "done" or "archived")
        {
            return Fail(Strings.Format("PlanStateRefused", "revise", state));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Fail(Strings.Get("PlanChangeNeedsReason"));
        }

        var units = ParseUnits(unitsJson, out var unitError);
        if (units is null)
        {
            return Fail(unitError);
        }

        var lines = Lines(text);
        var sectionStart = Array.FindIndex(lines, line => line == "## Units");
        if (sectionStart < 0)
        {
            return Fail(Strings.Get("PlanNoUnitsSection"));
        }

        var header = lines[..(sectionStart + 1)].ToList();
        var lastMeta = header.FindLastIndex(line => line.StartsWith(StatePrefix, StringComparison.Ordinal) || line.StartsWith(ChangePrefix, StringComparison.Ordinal));
        var anchor = lastMeta >= 0 ? lastMeta : header.FindIndex(line => line.StartsWith("# ", StringComparison.Ordinal));
        header.Insert(anchor + 1, ChangePrefix + reason.Trim());

        var blocks = new List<(int Number, string Status, string Text)>();
        for (var i = sectionStart + 1; i < lines.Length; i++)
        {
            var match = UnitHeader.Match(lines[i]);
            if (!match.Success)
            {
                continue;
            }

            var end = i + 1;
            while (end < lines.Length && !UnitHeader.IsMatch(lines[end]))
            {
                end++;
            }

            blocks.Add((int.Parse(match.Groups[1].Value), StatusAt(lines, i), string.Join('\n', lines[i..end]).TrimEnd()));
            i = end - 1;
        }

        var kept = blocks.Where(b => b.Status == "done").ToList();
        var first = kept.Count == 0 ? 1 : kept.Max(b => b.Number) + 1;

        var output = new System.Text.StringBuilder();
        output.Append(string.Join('\n', header)).Append('\n');
        foreach (var block in kept)
        {
            output.Append('\n').Append(block.Text).Append('\n');
        }

        for (var i = 0; i < units.Count; i++)
        {
            output.Append("\n### Unit ").Append(first + i).Append(": ").Append(units[i].Title.Trim()).Append("\nStatus: pending\n");
            if (!string.IsNullOrWhiteSpace(units[i].Body))
            {
                output.Append('\n').Append(units[i].Body.Trim()).Append('\n');
            }
        }

        File.WriteAllText(path, output.ToString());
        return PlanTools.Json(new { ok = true, path, kept = kept.Count, added = units.Count });
    }

    internal static string Archive(string root, string name)
    {
        if (!TryLoad(root, name, out var path, out var text, out var error))
        {
            return Fail(error);
        }

        var state = StateOf(text);
        if (state != "done")
        {
            return Fail(Strings.Format("PlanStateRefused", "archive", state));
        }

        var target = Path.Combine(Path.GetDirectoryName(path)!, "archived", name + ".md");
        if (File.Exists(target))
        {
            return Fail(Strings.Format("PlanArchiveExists", target));
        }

        SetState(path, "archived");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(path, target);
        return PlanTools.Json(new { ok = true, path = target, state = "archived" });
    }

    private static string[] Lines(string text) => text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

    private static string StateOf(string text)
    {
        foreach (var line in Lines(text))
        {
            if (line.StartsWith(StatePrefix, StringComparison.Ordinal))
            {
                return line[StatePrefix.Length..];
            }
        }

        return "draft";
    }

    private static void SetState(string path, string state)
    {
        var lines = File.ReadAllLines(path).ToList();
        var index = lines.FindIndex(line => line.StartsWith(StatePrefix, StringComparison.Ordinal));
        if (index >= 0)
        {
            lines[index] = StatePrefix + state;
        }
        else
        {
            lines.Insert(Math.Max(0, lines.FindIndex(line => line.StartsWith("# ", StringComparison.Ordinal)) + 1), StatePrefix + state);
        }

        File.WriteAllLines(path, lines);
    }

    private static bool AllDone(IReadOnlyList<string> lines)
    {
        var units = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            if (!UnitHeader.IsMatch(lines[i]))
            {
                continue;
            }

            units++;
            if (StatusAt(lines, i) != "done")
            {
                return false;
            }
        }

        return units > 0;
    }

    private static string StatusAt(IReadOnlyList<string> lines, int header) =>
        header + 1 < lines.Count && lines[header + 1].StartsWith("Status: ", StringComparison.Ordinal)
            ? lines[header + 1]["Status: ".Length..]
            : string.Empty;

    /// <summary>The line index just after a unit's Status block: its Review (two lines), Commit and Questions lines.</summary>
    private static int StatusBlockEnd(IReadOnlyList<string> lines, int header)
    {
        var pos = header + 2;
        while (pos < lines.Count)
        {
            if (lines[pos].StartsWith("Review: ", StringComparison.Ordinal))
            {
                pos += 2;
            }
            else if (lines[pos].StartsWith("Commit: ", StringComparison.Ordinal) || lines[pos].StartsWith("Questions: ", StringComparison.Ordinal))
            {
                pos += 1;
            }
            else
            {
                break;
            }
        }

        return Math.Min(pos, lines.Count);
    }

    private static bool QuestionsOn(IReadOnlyList<string> lines, int header)
    {
        var end = StatusBlockEnd(lines, header);
        for (var j = header + 2; j < end; j++)
        {
            if (lines[j] == "Questions: yes")
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsMeta(string line) =>
        line.StartsWith("Status: ", StringComparison.Ordinal)
        || line.StartsWith("Review: ", StringComparison.Ordinal)
        || line.StartsWith("Commit: ", StringComparison.Ordinal)
        || line.StartsWith("Questions: ", StringComparison.Ordinal);

    private static bool IsSectionEnd(string line) => UnitHeader.IsMatch(line) || line.StartsWith("## ", StringComparison.Ordinal);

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

    /// <summary>The line index of a unit's header, or -1.</summary>
    internal static int UnitIndex(IReadOnlyList<string> lines, int unit)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (UnitHeader.Match(lines[i]) is { Success: true } m && int.Parse(m.Groups[1].Value) == unit)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Hash of the review prompt and the unit's body. A review goes stale when either changes.</summary>
    internal static string ReviewHash(string prompt, IReadOnlyList<string> lines, int header)
    {
        var input = prompt + "\0" + UnitBody(lines, header);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)))[..12].ToLowerInvariant();
    }

    /// <summary>The unit's body: the lines after its status block up to the next unit or section.</summary>
    internal static string UnitBody(IReadOnlyList<string> lines, int header)
    {
        var body = new StringBuilder();
        for (var i = StatusBlockEnd(lines, header); i < lines.Count && !IsSectionEnd(lines[i]); i++)
        {
            body.Append(lines[i].TrimEnd('\r')).Append('\n');
        }

        return body.ToString().Trim();
    }

    /// <summary>True when the unit's Review line was recorded for the current prompt and unit body.</summary>
    private static bool ReviewIsCurrent(string root, IReadOnlyList<string> lines, int header)
    {
        if (header < 0 || header + 2 >= lines.Count || !lines[header + 2].StartsWith("Review: ", StringComparison.Ordinal))
        {
            return false;
        }

        var recorded = lines[header + 2].Split(" prompt=", StringSplitOptions.None)[^1];
        var prompt = new SettingsResolver(SettingsLocations.Global(), SettingsLocations.Repo(root)).ReviewPrompt();
        return recorded == ReviewHash(prompt, lines, header);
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
