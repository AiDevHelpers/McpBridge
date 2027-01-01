using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>The plan file format and its reads and writes. Paths are fixed under docs/plans; the name is checked before any path is built.</summary>
internal static class PlanDocument
{
    private static readonly Regex NamePattern = new("^[a-z0-9][a-z0-9-]{0,80}$", RegexOptions.CultureInvariant);
    private static readonly string[] Statuses = [PlanSchedule.StatusPending, PlanSchedule.StatusInProgress, PlanSchedule.StatusDone, PlanSchedule.StatusHeld];
    private static readonly Regex UnitHeader = new(@"^### Unit (\d+): (.*)$", RegexOptions.CultureInvariant);
    private const string StatusPrefix = "Status: ";
    private const string ReviewPrefix = "Review: ";
    private const string CommitPrefix = "Commit: ";
    private const string QuestionsPrefix = "Questions: ";
    private const string UnitsSection = "## Units";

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
                .Append(StatusPrefix).Append(PlanSchedule.StatusPending).Append('\n');
            if (!string.IsNullOrWhiteSpace(units[i].Body))
            {
                text.Append('\n').Append(units[i].Body.Trim()).Append('\n');
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Save(path, text.ToString());
        return PlanTools.Json(new { ok = true, path, units = units.Count });
    }

    /// <summary>True when the plan text has the approved state line.</summary>
    internal static bool IsApproved(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Any(line => line == "State: approved");

    /// <summary>How many unit headings (### Unit N: Title) the text has.</summary>
    internal static int CountUnits(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Count(line => UnitHeader.IsMatch(line));

    /// <summary>Saves the converted implementation plan as docs/plans/converted-&lt;name&gt;.md. Refuses a reply with no unit headings, and writes nothing then.</summary>
    internal static string? WriteConverted(string root, string name, string reply)
    {
        if (CountUnits(reply) == 0)
        {
            return Strings.Get("PlanConvertNoUnits");
        }

        var path = Path.Combine(Path.GetFullPath(root), "docs", "plans", "converted-" + name + ".md");
        File.WriteAllText(path, reply.Replace("\r\n", "\n").Trim() + "\n");
        return null;
    }

    /// <summary>
    /// Counts one re-review pass for a stage ("plan" or "implementation") in the plan header, up to the limit. Past the limit it allows nothing and asks the person
    /// whether to keep looping. The counts are kept on a Rechecks header line.
    /// </summary>
    internal static string Recheck(string root, string name, string? stage, int limit, bool resetLoop = false)
    {
        if (stage is not ("plan" or "implementation"))
        {
            return Fail(Strings.Get("PlanRecheckStage"));
        }

        if (!TryLoad(root, name, out var path, out var text, out var error))
        {
            return Fail(error);
        }

        var counts = RecheckCounts(text);
        var lines = File.ReadAllLines(path).ToList();
        var resetMark = ResetMark(text);
        if (resetLoop)
        {
            // A reset only follows the ask at the limit: the stage must have used all its passes.
            if (counts[stage] < limit)
            {
                return Fail(Strings.Get("PlanRecheckResetNeedsLimit"));
            }

            // Looping past the limit needs a problem entry added since the last reset: the flagged areas come first.
            var problems = ProblemCount(root, name);
            if (problems <= resetMark)
            {
                return Fail(Strings.Get("PlanRecheckNeedsProblem"));
            }

            // The person said yes to looping again past the limit: restart this stage's count and record it.
            counts[stage] = 0;
            resetMark = problems;
            lines.Add($"Rechecks reset: {stage} (loop count restarted)");
        }

        var used = counts[stage];
        if (used >= limit)
        {
            return PlanTools.Json(new { ok = true, stage, allowed = false, ask = true, passesUsed = used, limit, question = Strings.Get("PlanRecheckAsk") });
        }

        counts[stage] = used + 1;
        UpsertHeader(lines, RecheckPrefix, $"plan={counts["plan"]} implementation={counts["implementation"]} reset={resetMark}");
        Save(path, string.Join("\n", lines) + "\n");
        return PlanTools.Json(new { ok = true, stage, allowed = true, ask = false, passesUsed = used + 1, limit });
    }

    /// <summary>The plan's context file: goal and problem entries, kept beside the plan.</summary>
    internal static string ContextPath(string root, string name) => Path.Combine(root, "docs", "plans", "context-" + name + ".md");

    /// <summary>Appends a dated goal or problem entry to the plan's context file. Goal frames the plan; problem names the flagged areas before a new loop set.</summary>
    internal static string AddContext(string root, string name, string? stage, string? text)
    {
        if (stage is not ("goal" or "problem"))
        {
            return Fail(Strings.Get("PlanContextStage"));
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return Fail(Strings.Get("PlanContextEmpty"));
        }

        if (!TryLoad(root, name, out _, out _, out var error))
        {
            return Fail(error);
        }

        File.AppendAllText(ContextPath(root, name), $"## {stage} {DateTime.UtcNow:yyyy-MM-dd HH:mm}\n{text.Trim()}\n\n");
        return PlanTools.Json(new { ok = true, stage, problems = ProblemCount(root, name) });
    }

    /// <summary>True when the plan has a goal context entry.</summary>
    internal static bool HasGoal(string root, string name) =>
        File.Exists(ContextPath(root, name)) && File.ReadAllText(ContextPath(root, name)).Contains("## goal ", StringComparison.Ordinal);

    /// <summary>How many problem entries the plan's context file holds.</summary>
    internal static int ProblemCount(string root, string name)
    {
        var path = ContextPath(root, name);
        return File.Exists(path) ? Regex.Matches(File.ReadAllText(path), "^## problem ", RegexOptions.Multiline).Count : 0;
    }

    /// <summary>The plan's context text, appended to each review request so the reviewer sees the goal and the flagged areas. Empty when there is none.</summary>
    internal static string ContextBrief(string root, string name)
    {
        var path = ContextPath(root, name);
        return File.Exists(path) ? "\n\nPlan context (goal, then flagged areas):\n" + File.ReadAllText(path).Trim() : string.Empty;
    }

    /// <summary>The problem-entry count at the last loop reset, read from the Rechecks header's reset= key. Zero when absent.</summary>
    private static int ResetMark(string text)
    {
        var match = Regex.Match(text.Replace("\r\n", "\n"), "^Rechecks: .*reset=(\\d+)", RegexOptions.Multiline);
        return match.Success ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
    }

    private const string RecheckPrefix = "Rechecks: ";

    /// <summary>The re-review passes used so far for each stage, read from the Rechecks header line. Zero when the line is absent.</summary>
    private static Dictionary<string, int> RecheckCounts(string text)
    {
        var counts = new Dictionary<string, int> { ["plan"] = 0, ["implementation"] = 0 };
        var line = text.Replace("\r\n", "\n").Split('\n').FirstOrDefault(candidate => candidate.StartsWith(RecheckPrefix, StringComparison.Ordinal));
        if (line is null)
        {
            return counts;
        }

        foreach (Match pair in Regex.Matches(line, @"(plan|implementation)=(\d+)"))
        {
            counts[pair.Groups[1].Value] = int.Parse(pair.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        return counts;
    }

    /// <summary>
    /// The run range of a converted implementation plan: its unit count read from docs/plans/converted-&lt;name&gt;.md, and the command that runs them all.
    /// Refused when the file is missing or has no unit headings. Starts nothing.
    /// </summary>
    internal static string Range(string root, string name)
    {
        if (!Valid(name, out var error))
        {
            return Fail(error);
        }

        var path = Path.Combine(Path.GetFullPath(root), "docs", "plans", "converted-" + name + ".md");
        if (!File.Exists(path))
        {
            return Fail(Strings.Get("PlanRangeNoConverted"));
        }

        var count = CountUnits(File.ReadAllText(path));
        if (count == 0)
        {
            return Fail(Strings.Get("PlanRangeNoUnits"));
        }

        return PlanTools.Json(new { ok = true, path, units = count, command = Strings.Format("PlanRangeCommand", count) });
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

        var masterError = PlanMaster.Check(root, name, File.ReadAllText(path));
        if (masterError is not null)
        {
            return Fail(masterError);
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

            var statusLine = i + 1 < lines.Length && lines[i + 1].StartsWith(StatusPrefix, StringComparison.Ordinal) ? lines[i + 1] : StatusPrefix;
            listed.Add(new { number = int.Parse(header.Groups[1].Value), title = header.Groups[2].Value, status = statusLine[StatusPrefix.Length..], questions = QuestionsOn(lines, i) });
        }

        return PlanTools.Json(new { ok = true, path, title = TitleOf(lines), units = listed });
    }

    internal static string SetStatus(string root, string name, int unit, string? status, string? commit, bool? questions, int maxConcurrent)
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
        var index = UnitIndex(lines, unit);
        if (index < 0 || index + 1 >= lines.Count || !lines[index + 1].StartsWith(StatusPrefix, StringComparison.Ordinal))
        {
            return Fail(Strings.Format("PlanUnitMissing", unit));
        }

        if (status == PlanSchedule.StatusInProgress && !ReviewIsCurrent(root, lines, index))
        {
            return Fail(Strings.Format("PlanReviewMissing", unit));
        }

        if (status == PlanSchedule.StatusInProgress)
        {
            var units = ScheduleUnits(lines);
            var refusal = PlanSchedule.StartRefusal(units, units.FindIndex(candidate => candidate.Number == unit), ConcurrencyIsCurrent(lines, units), maxConcurrent);
            if (refusal is not null)
            {
                return Fail(refusal);
            }
        }

        lines[index + 1] = StatusPrefix + status;
        if (!string.IsNullOrWhiteSpace(commit))
        {
            SetCommit(lines, index, commit.Trim());
        }

        if (questions is not null)
        {
            SetQuestions(lines, index, questions.Value);
        }

        Save(path, lines);
        if (AllDone(lines))
        {
            SetState(path, "done");
        }

        return PlanTools.Json(new { ok = true, path, unit, status });
    }

    /// <summary>Sets the unit's Commit line directly under its Status line, after the Review lines when there are any.</summary>
    private static void SetCommit(List<string> lines, int index, string commit)
    {
        var at = Math.Min(index + 2, lines.Count);
        if (at < lines.Count && lines[at].StartsWith(ReviewPrefix, StringComparison.Ordinal))
        {
            at = Math.Min(at + 2, lines.Count);
        }

        if (at < lines.Count && lines[at].StartsWith(CommitPrefix, StringComparison.Ordinal))
        {
            lines[at] = CommitPrefix + commit;
        }
        else
        {
            lines.Insert(at, CommitPrefix + commit);
        }
    }

    /// <summary>Stores a Questions line in the unit's status block (true), or removes it (false).</summary>
    private static void SetQuestions(List<string> lines, int index, bool questions)
    {
        var existing = -1;
        var blockEnd = StatusBlockEnd(lines, index);
        for (var j = index + 2; j < blockEnd; j++)
        {
            if (lines[j].StartsWith(QuestionsPrefix, StringComparison.Ordinal))
            {
                existing = j;
                break;
            }
        }

        if (questions)
        {
            if (existing >= 0)
            {
                lines[existing] = QuestionsPrefix + "yes";
            }
            else
            {
                lines.Insert(DependsLineIndex(lines, index, blockEnd), QuestionsPrefix + "yes");
            }
        }
        else if (existing >= 0)
        {
            lines.RemoveAt(existing);
        }
    }

    private const string StatePrefix = "State: ";
    private const string ChangePrefix = "Change: ";

    internal static string Implement(string root, string name, string? worktree, string? branch, string modelType, string model, int maxConcurrent)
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
        var planUnits = ScheduleUnits(lines);
        // The converted implementation plan, when convert wrote one, is the source of the steps; otherwise the approved plan is.
        var convertedPath = Path.Combine(Path.GetDirectoryName(path)!, "converted-" + name + ".md");
        var units = File.Exists(convertedPath) ? ScheduleUnits(Lines(File.ReadAllText(convertedPath))) : planUnits;
        var output = new System.Text.StringBuilder();
        output.Append("# Implement: ").Append(TitleOf(lines)).Append('\n')
            .Append("Plan: docs/plans/").Append(name).Append(".md\n")
            .Append("Worktree: ").Append(worktree.Trim()).Append('\n')
            .Append("Branch: ").Append(branch.Trim()).Append('\n')
            .Append('\n').Append(Strings.Get("PlanStepTools")).Append('\n')
            .Append('\n').Append(Strings.Get("PlanStepBuild")).Append('\n');
        foreach (var unit in units)
        {
            output.Append("\n## Unit ").Append(unit.Number).Append(": ").Append(unit.Title).Append("\n\n");
            if (unit.Body.Length > 0)
            {
                output.Append(unit.Body).Append("\n\n");
            }

            output.Append(Strings.Get("PlanStepRed")).Append('\n')
                .Append(Strings.Get("PlanStepImplement")).Append('\n')
                .Append(Strings.Get("PlanStepQuality")).Append('\n')
                .Append(Strings.Get("PlanStepVerify")).Append('\n')
                .Append(Strings.Get("PlanStepSubmodules")).Append('\n')
                .Append(Strings.Get("PlanStepCommit")).Append('\n')
                .Append(Strings.Get("PlanStepMerge")).Append('\n')
                .Append(Strings.Get("PlanStepMainBuild")).Append('\n')
                .Append(Strings.Get("PlanStepCleanUp")).Append('\n');
        }

        Save(stepsPath, output.ToString());

        var planLines = File.ReadAllLines(path).ToList();
        UpsertHeader(planLines, StatePrefix, "implementing");
        UpsertHeader(planLines, "Worktree: ", worktree.Trim());
        UpsertHeader(planLines, "Branch: ", branch.Trim());
        Save(path, planLines);
        return PlanTools.Json(new { ok = true, path = stepsPath, plan = path, units = units.Count, state = "implementing", orchestrator = new { modelType, model }, concurrencyReviewed = ConcurrencyIsCurrent(lines, planUnits), maxConcurrent });
    }

    /// <summary>Sets a header line (State, Worktree, Branch or Concurrency) above "## Units": replaces the one there, or adds it after the State or Change line. Lines below the header are never read or changed.</summary>
    private static void UpsertHeader(List<string> lines, string prefix, string value)
    {
        var line = prefix + value;
        var header = lines.Take(HeaderEnd(lines)).ToList();
        var index = header.FindIndex(existing => existing.StartsWith(prefix, StringComparison.Ordinal));
        if (index >= 0)
        {
            lines[index] = line;
            return;
        }

        var anchor = header.FindLastIndex(existing => existing.StartsWith(StatePrefix, StringComparison.Ordinal) || existing.StartsWith(ChangePrefix, StringComparison.Ordinal));
        if (anchor < 0)
        {
            anchor = header.FindIndex(existing => existing.StartsWith("# ", StringComparison.Ordinal));
        }

        lines.Insert(anchor + 1, line);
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

    internal static string Next(string root, string name, string? orchestratorModelType, string? orchestratorModel, string? orchestratorError, int maxConcurrent)
    {
        if (!TryLoad(root, name, out var path, out var text, out var error))
        {
            return Fail(error);
        }

        var lines = Lines(text);
        var units = ScheduleUnits(lines);
        var reviewed = ConcurrencyIsCurrent(lines, units);
        var (running, ready, blocked) = PlanSchedule.Compute(units, reviewed, maxConcurrent);
        var readyItems = ready.Select(unit => new { number = unit.Number, title = unit.Title, body = unit.Body }).ToList();
        var first = units.FindIndex(unit => unit.Status is not (PlanSchedule.StatusDone or PlanSchedule.StatusHeld));
        if (first < 0)
        {
            return PlanTools.Json(new { ok = true, path, complete = true, maxConcurrent, concurrencyReviewed = reviewed, running, ready = readyItems, blocked });
        }

        var current = units[first];
        return PlanTools.Json(new
        {
            ok = true,
            path,
            maxConcurrent,
            concurrencyReviewed = reviewed,
            running,
            ready = readyItems,
            blocked,
            number = current.Number,
            title = current.Title,
            status = current.Status,
            body = current.Body,
            orchestrator = orchestratorModelType is null ? (object?)null : new { modelType = orchestratorModelType, model = orchestratorModel },
            orchestratorError,
        });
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

        if (ScheduleUnits(Lines(text)).Any(unit => unit.Status == PlanSchedule.StatusInProgress))
        {
            return Fail(Strings.Get("PlanReviseWhileRunning"));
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
        var sectionStart = Array.FindIndex(lines, line => line == UnitsSection);
        if (sectionStart < 0)
        {
            return Fail(Strings.Get("PlanNoUnitsSection"));
        }

        var header = lines[..(sectionStart + 1)].ToList();
        header.RemoveAll(line => line.StartsWith(PlanSchedule.ConcurrencyPrefix, StringComparison.Ordinal));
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

            var statusEnd = StatusBlockEnd(lines, i);
            var blockLines = lines[i..end].Where((line, offset) => i + offset >= statusEnd || !line.StartsWith(PlanSchedule.DependsPrefix, StringComparison.Ordinal));
            blocks.Add((int.Parse(match.Groups[1].Value), StatusAt(lines, i), string.Join('\n', blockLines).TrimEnd()));
            i = end - 1;
        }

        var kept = blocks.Where(b => b.Status == PlanSchedule.StatusDone).ToList();
        var first = kept.Count == 0 ? 1 : kept.Max(b => b.Number) + 1;

        var output = new System.Text.StringBuilder();
        output.Append(string.Join('\n', header)).Append('\n');
        foreach (var block in kept)
        {
            output.Append('\n').Append(block.Text).Append('\n');
        }

        for (var i = 0; i < units.Count; i++)
        {
            output.Append("\n### Unit ").Append(first + i).Append(": ").Append(units[i].Title.Trim()).Append('\n').Append(StatusPrefix).Append(PlanSchedule.StatusPending).Append('\n');
            if (!string.IsNullOrWhiteSpace(units[i].Body))
            {
                output.Append('\n').Append(units[i].Body.Trim()).Append('\n');
            }
        }

        Save(path, output.ToString());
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

    /// <summary>Writes a plan or steps file with LF line endings and one final newline.</summary>
    private static void Save(string path, IEnumerable<string> lines) => Save(path, string.Join('\n', lines));

    private static void Save(string path, string text) => File.WriteAllText(path, text.Replace("\r\n", "\n").TrimEnd('\n') + "\n");

    /// <summary>The line index of "## Units": the plan header is every line before it. The whole file when there is no such line.</summary>
    private static int HeaderEnd(IReadOnlyList<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i] == UnitsSection)
            {
                return i;
            }
        }

        return lines.Count;
    }

    private static string[] Lines(string text) => text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

    private static string StateOf(string text)
    {
        var lines = Lines(text);
        foreach (var line in lines.Take(HeaderEnd(lines)))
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
        var index = lines.Take(HeaderEnd(lines)).ToList().FindIndex(line => line.StartsWith(StatePrefix, StringComparison.Ordinal));
        if (index >= 0)
        {
            lines[index] = StatePrefix + state;
        }
        else
        {
            lines.Insert(Math.Max(0, lines.FindIndex(line => line.StartsWith("# ", StringComparison.Ordinal)) + 1), StatePrefix + state);
        }

        Save(path, lines);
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
            if (StatusAt(lines, i) != PlanSchedule.StatusDone)
            {
                return false;
            }
        }

        return units > 0;
    }

    private static string StatusAt(IReadOnlyList<string> lines, int header) =>
        header + 1 < lines.Count && lines[header + 1].StartsWith(StatusPrefix, StringComparison.Ordinal)
            ? lines[header + 1][StatusPrefix.Length..]
            : string.Empty;

    /// <summary>The line index just after a unit's Status block: its Review (two lines), Commit, Questions and Depends lines.</summary>
    private static int StatusBlockEnd(IReadOnlyList<string> lines, int header)
    {
        var pos = header + 2;
        while (pos < lines.Count)
        {
            if (lines[pos].StartsWith(ReviewPrefix, StringComparison.Ordinal))
            {
                pos += 2;
            }
            else if (lines[pos].StartsWith(CommitPrefix, StringComparison.Ordinal) || lines[pos].StartsWith(QuestionsPrefix, StringComparison.Ordinal) || lines[pos].StartsWith(PlanSchedule.DependsPrefix, StringComparison.Ordinal))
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

    /// <summary>Where a new Questions line goes: before the unit's Depends line when it has one, else at the end of the block.</summary>
    private static int DependsLineIndex(IReadOnlyList<string> lines, int header, int blockEnd)
    {
        for (var j = header + 2; j < blockEnd; j++)
        {
            if (lines[j].StartsWith(PlanSchedule.DependsPrefix, StringComparison.Ordinal))
            {
                return j;
            }
        }

        return blockEnd;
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
        var masterError = PlanMaster.Check(root, name, text);
        if (masterError is not null)
        {
            error = masterError;
            return false;
        }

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
        return AiDevHelpers.Common.Sha256Hex.OfText(input)[..12].ToLowerInvariant();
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
        if (header < 0 || header + 2 >= lines.Count || !lines[header + 2].StartsWith(ReviewPrefix, StringComparison.Ordinal))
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
        if (index < 0 || index + 1 >= lines.Count || !lines[index + 1].StartsWith(StatusPrefix, StringComparison.Ordinal))
        {
            return Strings.Format("PlanUnitMissing", unit);
        }

        if (index + 2 < lines.Count && lines[index + 2].StartsWith(ReviewPrefix, StringComparison.Ordinal))
        {
            lines.RemoveRange(index + 2, Math.Min(2, lines.Count - index - 2));
        }

        var body = string.Join(' ', findings.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        lines.InsertRange(index + 2, [$"Review: model={model} prompt={promptHash}", body]);
        Save(path, lines);
        return null;
    }

    /// <summary>Every unit as the schedule sees it, with its status, body and recorded Depends line.</summary>
    private static List<PlanSchedule.Unit> ScheduleUnits(IReadOnlyList<string> lines)
    {
        var units = new List<PlanSchedule.Unit>();
        for (var i = 0; i < lines.Count; i++)
        {
            var header = UnitHeader.Match(lines[i]);
            if (header.Success)
            {
                units.Add(new PlanSchedule.Unit(int.Parse(header.Groups[1].Value), header.Groups[2].Value, StatusAt(lines, i), UnitBody(lines, i), DependsAt(lines, i)));
            }
        }

        return units;
    }

    private static IReadOnlyList<int>? DependsAt(IReadOnlyList<string> lines, int header)
    {
        var end = StatusBlockEnd(lines, header);
        for (var j = header + 2; j < end; j++)
        {
            if (lines[j].StartsWith(PlanSchedule.DependsPrefix, StringComparison.Ordinal))
            {
                return PlanSchedule.ParseDependsLine(lines[j]);
            }
        }

        return null;
    }

    /// <summary>True when the plan's Concurrency line holds the hash of the units as they are now.</summary>
    private static bool ConcurrencyIsCurrent(IReadOnlyList<string> lines, IReadOnlyList<PlanSchedule.Unit> units)
    {
        var recorded = lines.Take(HeaderEnd(lines)).FirstOrDefault(line => line.StartsWith(PlanSchedule.ConcurrencyPrefix, StringComparison.Ordinal));
        return recorded is not null && recorded[PlanSchedule.ConcurrencyPrefix.Length..] == PlanSchedule.Hash(units);
    }

    /// <summary>The concurrency request: the number, title and body of every unit.</summary>
    internal static string ConcurrencyRequest(string text)
    {
        var listed = string.Concat(ScheduleUnits(Lines(text)).Select(unit =>
        {
            var marker = unit.Status == PlanSchedule.StatusDone ? " (done)" : string.Empty;
            return $"Unit {unit.Number}{marker}: {unit.Title}\n{unit.Body}\n\n";
        }));
        return Strings.Format("PlanConcurrencyRequest", listed.TrimEnd());
    }

    /// <summary>Records the concurrency reply: a Depends line for each unit not done, and the Concurrency line with the hash of all units. Returns the error, or null.</summary>
    internal static string? WriteConcurrency(string path, string reply)
    {
        var lines = File.ReadAllLines(path).ToList();
        var units = ScheduleUnits(lines);
        var notDone = units.Where(unit => unit.Status != PlanSchedule.StatusDone).Select(unit => unit.Number).ToHashSet();
        if (!PlanConcurrencyReply.TryParse(reply, units.Select(unit => unit.Number).ToList(), notDone, out var dependsOn, out var error))
        {
            return error;
        }

        var hash = PlanSchedule.Hash(units);
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var header = UnitHeader.Match(lines[i]);
            if (!header.Success || !dependsOn.TryGetValue(int.Parse(header.Groups[1].Value), out var deps))
            {
                continue;
            }

            if (i + 1 >= lines.Count || !lines[i + 1].StartsWith(StatusPrefix, StringComparison.Ordinal))
            {
                return Strings.Format("PlanUnitMissing", header.Groups[1].Value);
            }

            var end = StatusBlockEnd(lines, i);
            for (var j = i + 2; j < end; j++)
            {
                if (lines[j].StartsWith(PlanSchedule.DependsPrefix, StringComparison.Ordinal))
                {
                    lines.RemoveAt(j);
                    break;
                }
            }

            lines.Insert(StatusBlockEnd(lines, i), PlanSchedule.FormatDependsLine(deps));
        }

        UpsertHeader(lines, PlanSchedule.ConcurrencyPrefix, hash);
        Save(path, lines);
        return null;
    }

    private static string TitleOf(string[] lines) =>
        lines.FirstOrDefault(line => line.StartsWith("# ", StringComparison.Ordinal))?[2..] ?? string.Empty;

    internal static bool Valid(string name, out string error)
    {
        if (!NamePattern.IsMatch(name ?? string.Empty))
        {
            error = Strings.Get("PlanNameInvalid");
            return false;
        }

        error = string.Empty;
        return true;
    }

    internal static string PathFor(string root, string name) =>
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
                if (!HasSteps(body))
                {
                    error = Strings.Format("PlanUnitNeedsSteps", list.Count + 1, title.Trim());
                    return null;
                }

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

    /// <summary>A unit's steps are its checkbox lines.</summary>
    private static bool HasSteps(string body) => body.Split('\n').Any(line => line.TrimStart().StartsWith("- [ ]", StringComparison.Ordinal));

    internal static string Fail(string error) => PlanTools.Json(new { ok = false, error });
}
