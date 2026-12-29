using System.Text.Json;

namespace AiDevHelpers.Helpers.GateHelper;

/// <summary>What a gate step does. Command runs a tool; PackageUpdate applies package updates (plan unit 2 runs it).</summary>
public enum GateStepKind
{
    Command,
    PackageUpdate,
    Tool,
    VerifyAfterUpdate,
}

/// <summary>One command of the gate. AllowFailure is for reports that are advisory (such as vulnerable packages).</summary>
public sealed record GateStep(
    string Name,
    string Tool,
    IReadOnlyList<string> Arguments,
    bool AllowFailure = false,
    GateStepKind Kind = GateStepKind.Command,
    string? WorkingDirectory = null,
    string? Covers = null)
{
    /// <summary>The one text the plan and the result show: an empty or spaced part is quoted.</summary>
    public string CommandText => string.Join(
        " ",
        new[] { Tool }.Concat(Arguments).Select(p => p.Length == 0 || p.Any(char.IsWhiteSpace) ? "\"" + p + "\"" : p));
}

/// <summary>Runs one gate command. Injected so tests don't start tools.</summary>
public interface IGateRunner
{
    Task<(int ExitCode, string Output)> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default);
}

/// <summary>Runs one tool step and returns the tool's JSON reply. The real one is plan unit 2; tests fake it.</summary>
public interface IGateToolRunner
{
    Task<string> RunAsync(GateStep step, string workingDirectory, CancellationToken ct = default);
}

/// <summary>Decides from a tool's JSON reply whether the step passed. A reply that is not a JSON object, or has ok false, fails.</summary>
public static class ToolStepVerdict
{
    public static bool Passed(string tool, string reply)
    {
        try
        {
            using var doc = JsonDocument.Parse(reply);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || (Property(root, "ok") is { } ok && ok.ValueKind != JsonValueKind.True))
            {
                return false;
            }

            return tool switch
            {
                "lint_check" or "project_audit" => !Findings(root, "severity").Contains("error"),
                "resx_check" => !Findings(root, "kind").Contains("missing"),
                "localization_sync_check" => !Findings(root, "kind").Any(k => k is "missing" or "placeholder-mismatch"),
                "run_tests" => TestsPassed(root),
                _ => true,
            };
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TestsPassed(JsonElement root)
    {
        if (Property(root, "passed") is { ValueKind: JsonValueKind.False })
        {
            return false;
        }

        return !(Property(root, "summary") is { ValueKind: JsonValueKind.Object } summary
            && Property(summary, "failed") is { ValueKind: JsonValueKind.Number } failed
            && failed.GetInt32() > 0);
    }

    private static IEnumerable<string> Findings(JsonElement root, string key) =>
        Property(root, "findings") is { ValueKind: JsonValueKind.Array } findings
            ? findings.EnumerateArray()
                .Select(f => f.ValueKind == JsonValueKind.Object && Property(f, key) is { ValueKind: JsonValueKind.String } v ? v.GetString()! : string.Empty)
                .ToList()
            : [];

    // The tools serialize some replies with record names (PascalCase) and some with anonymous lower-case names.
    private static JsonElement? Property(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }
}

/// <summary>The result of one step. Skipped steps never ran because an earlier step failed.</summary>
public sealed record GateStepResult(string Name, string Command, bool Passed, bool Skipped, int ExitCode, string Output);

/// <summary>Gate mode. Lite runs the repo's lite-gate.md checks over what changed; full runs the full-gate reference.</summary>
public enum GateMode
{
    Full,
    Lite,
}

/// <summary>
/// Full gate (D6). Steps come from <c>.claude/reference/full-gate.md</c> when it exists: each line of its
/// <c>gate</c> code block is one command, split on spaces. Otherwise the stack is detected from root files
/// (dotnet, npm, pip, go, cargo), following the full-gate skill. The lite gate is <see cref="LitePlanner"/>.
/// </summary>
public static class GatePlanner
{
    public const string ReferencePath = ".claude/reference/full-gate.md";

    /// <summary>The annotation line that declares what the next step covers, e.g. "# covers: build path/to/solution".</summary>
    internal const string CoversPrefix = "# covers:";

    /// <summary>Reads the mode text: empty or omitted is full; lite and full are case-insensitive; anything else is an error.</summary>
    public static GateMode ParseMode(string? text) => string.IsNullOrWhiteSpace(text)
        ? GateMode.Full
        : text.Trim().ToLowerInvariant() switch
        {
            "full" => GateMode.Full,
            "lite" => GateMode.Lite,
            _ => throw new ArgumentException(Strings.Format("UnknownMode", text), nameof(text)),
        };

    /// <summary>The planned steps for a root. Package updates are dropped when the repo opted out in repo-rules.json.</summary>
    public static IReadOnlyList<GateStep> Plan(string root, List<string>? warnings = null)
    {
        var options = GateRepoOptions.Read(root, warnings);
        var steps = PlanSteps(root, warnings);
        if (!options.PackageUpdates)
        {
            steps = steps.Where(s => s.Kind != GateStepKind.PackageUpdate).ToList();
        }

        return DropProtected(root, DropExcluded(root, steps, options.ExcludedSubmodules, warnings), options, warnings);
    }

    /// <summary>
    /// A protected superproject branch gets no package update or verify step anywhere; a protected submodule gets no update of its own.
    /// Both use the superproject's protected branches, and the checks still run.
    /// </summary>
    private static IReadOnlyList<GateStep> DropProtected(string root, IReadOnlyList<GateStep> steps, GateRepoOptions options, List<string>? warnings)
    {
        if (!steps.Any(s => s.Kind is GateStepKind.PackageUpdate or GateStepKind.VerifyAfterUpdate))
        {
            return steps;
        }

        if (GitHead.IsProtected(root, options))
        {
            warnings?.Add(Strings.Get("ProtectedSuperproject"));
            return steps.Where(s => s.Kind is not (GateStepKind.PackageUpdate or GateStepKind.VerifyAfterUpdate)).ToList();
        }

        return steps.Where(s =>
        {
            if (s.Kind != GateStepKind.PackageUpdate || s.WorkingDirectory is null || !GitHead.IsProtected(s.WorkingDirectory, options))
            {
                return true;
            }

            warnings?.Add(Strings.Format("ProtectedSubmodule", Path.GetRelativePath(root, s.WorkingDirectory).Replace('\\', '/')));
            return false;
        }).ToList();
    }

    /// <summary>Drops steps that run inside an excluded submodule. Root-level steps are kept.</summary>
    private static IReadOnlyList<GateStep> DropExcluded(string root, IReadOnlyList<GateStep> steps, IReadOnlyList<string> excluded, List<string>? warnings)
    {
        if (excluded.Count == 0)
        {
            return steps;
        }

        var blocked = excluded.Select(f => FolderPrefix(Path.Combine(root, f.Replace('/', Path.DirectorySeparatorChar)))).ToList();
        foreach (var folder in excluded)
        {
            warnings?.Add(Strings.Format("SubmoduleExcluded", folder));
        }

        return steps
            .Where(s => s.WorkingDirectory is null || !blocked.Any(b => FolderPrefix(s.WorkingDirectory).StartsWith(b, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private static string FolderPrefix(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

    private static IReadOnlyList<GateStep> PlanSteps(string root, List<string>? warnings)
    {
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException(Strings.Format("FolderNotFound", root));
        }

        // Every package update comes first (root, then submodules), so the checks after it see the new versions.
        var steps = UpdateSteps(root, warnings).ToList();
        var covered = new List<GateStep>();
        var reference = Path.Combine(root, ReferencePath.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(reference))
        {
            // With two solutions the explicit reference still runs; nothing is selected, so nothing is updated or added.
            covered = FromReference(File.ReadAllText(reference)).Where(s => !IsDotnetOutdatedLine(s)).ToList();
            if (HasTwoSolutions(root))
            {
                if (GateRepoOptions.Read(root).PackageUpdates)
                {
                    warnings?.Add(Strings.Format("RootTwoSolutions", root));
                }

                steps.AddRange(covered);
            }
            else if (SelectSolution(root) is { } solution)
            {
                var verbs = SubmoduleDotnetVerbs(solution);
                steps.AddRange(verbs.Where(v => v.Arguments[0] == "build" && !IsCovered(covered, "build", solution)));
                steps.AddRange(covered);
                steps.AddRange(verbs.Where(v => v.Arguments[0] == "test" && !IsCovered(covered, "test", solution)));
            }
            else
            {
                steps.AddRange(covered);
            }
        }
        else
        {
            steps.AddRange(DetectStack(root, GateSubmodules.Discover(root)).Where(s => s.Kind != GateStepKind.PackageUpdate));
        }

        // Each submodule adds its own stack steps, run in its own folder.
        foreach (var folder in GateSubmodules.Discover(root))
        {
            var directory = Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar));
            var own = new List<GateStep>();
            if (IsAmbiguous(directory))
            {
                // Two solutions: no package update (the submodule's solution is ambiguous), but each solution is built and tested.
                warnings?.Add(Strings.Format("SubmoduleTwoSolutions", folder));
                own.AddRange(PerSolutionSteps(directory));
            }
            else
            {
                if (SelectSolution(directory) is { } solution)
                {
                    var path = folder + "/" + solution;
                    own.AddRange(SubmoduleDotnetVerbs(solution).Where(v => v.Arguments[0] is not ("build" or "test") || !IsCovered(covered, v.Arguments[0], path)));
                }

                own.AddRange(StackSteps(directory).Where(IsSubmoduleStackVerb));
            }

            steps.AddRange(own.Select(s => s with { Name = folder + ": " + s.Name, WorkingDirectory = directory }));
        }

        return steps;
    }

    private static bool IsAmbiguous(string directory) =>
        SolutionsOfKind(directory, ".slnx").Count + SolutionsOfKind(directory, ".sln").Count > 1;

    /// <summary>True when a reference command, or its covers line, already builds or tests that solution.</summary>
    private static bool IsCovered(IReadOnlyList<GateStep> reference, string verb, string solution)
    {
        static string Clean(string p) => p.Replace('\\', '/').TrimStart('.', '/');
        return reference.Any(s =>
            (s.Covers?.Split(' ', 2) is [var covers, var target] && covers == verb && Clean(target).Equals(solution, StringComparison.OrdinalIgnoreCase))
            || (s.Tool == "dotnet" && s.Arguments.Count > 0 && s.Arguments[0] == verb
                && s.Arguments.Any(a => Clean(a).Equals(solution, StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>The non-dotnet verbs a submodule gets: npm build, test and lint, pytest, go and cargo build and test.</summary>
    private static bool IsSubmoduleStackVerb(GateStep step) => step.Tool switch
    {
        "npm" => step.Arguments is ["run", "build" or "test" or "lint"],
        "pytest" or "cargo" => true,
        "go" => step.Arguments[0] is "build" or "test",
        _ => false,
    };

    /// <summary>
    /// One update per repo with a selected solution: root first, then submodules. A repo is left out when it or a parent opted out
    /// or when it has two solutions. Each excludes the submodules under it.
    /// </summary>
    internal static IReadOnlyList<GateStep> UpdateSteps(string root, List<string>? warnings)
    {
        var steps = new List<GateStep>();
        if (!GateRepoOptions.Read(root).PackageUpdates)
        {
            return steps;
        }

        var all = GateSubmodules.AllPaths(root);
        if (!HasTwoSolutions(root) && SelectSolution(root) is { } rootSolution)
        {
            steps.Add(PackageUpdateStep(rootSolution, all));
        }

        var submodules = GateSubmodules.Discover(root);
        foreach (var folder in submodules)
        {
            var directory = Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar));
            if (IsAmbiguous(directory) || SelectSolution(directory) is not { } solution)
            {
                continue;
            }

            var optedOut = submodules
                .Where(p => folder.Equals(p, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase))
                .Any(p => !GateRepoOptions.Read(Path.Combine(root, p.Replace('/', Path.DirectorySeparatorChar)), warnings).PackageUpdates);
            if (optedOut)
            {
                continue;
            }

            var nested = all.Where(p => p.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)).Select(p => p[(folder.Length + 1)..]).ToList();
            steps.Add(PackageUpdateStep(solution, nested) with { Name = folder + ": " + Strings.Get("PackageUpdateStepName"), WorkingDirectory = directory });
        }

        return steps;
    }

    /// <summary>The submodule verbs for each solution in a folder, with no package update.</summary>
    internal static IReadOnlyList<GateStep> PerSolutionSteps(string directory) =>
        SolutionsOfKind(directory, ".slnx").Concat(SolutionsOfKind(directory, ".sln"))
            .SelectMany(SubmoduleDotnetVerbs)
            .ToList();

    /// <summary>Build, lint, format check and test for one submodule solution. Nothing here writes a source file.</summary>
    private static IReadOnlyList<GateStep> SubmoduleDotnetVerbs(string sln) =>
    [
        new("dotnet build", "dotnet", ["build", "-c", "Release", "-warnaserror", "--no-incremental", sln]),
        new("dotnet lint", "dotnet", ["format", "analyzers", sln, "--verify-no-changes"]),
        new("dotnet format", "dotnet", ["format", sln, "--verify-no-changes"]),
        new("dotnet test", "dotnet", ["test", "-c", "Release", "--filter", "Category!=Tpm", sln]),
    ];

    /// <summary>The PackageUpdate step for a solution at the root. Used by the full and lite plans.</summary>
    public static GateStep PackageUpdateFor(string solution, IReadOnlyList<string> submodules) => PackageUpdateStep(solution, submodules);

    /// <summary>The update for a root solution. Submodule folders are listed as --exclude pairs: their projects belong to the submodule's own update.</summary>
    private static GateStep PackageUpdateStep(string solution, IReadOnlyList<string> submodules)
    {
        var args = new List<string> { solution };
        foreach (var folder in submodules)
        {
            args.Add("--exclude");
            args.Add(folder);
        }

        return new(Strings.Get("PackageUpdateStepName"), "dotnet", args, Kind: GateStepKind.PackageUpdate);
    }

    /// <summary>A dotnet package list --outdated line (either verb order, with or without --include-transitive).</summary>
    private static bool IsDotnetOutdatedLine(GateStep step) =>
        step.Tool == "dotnet"
        && step.Arguments.Contains("list", StringComparer.Ordinal)
        && step.Arguments.Contains("package", StringComparer.Ordinal)
        && step.Arguments.Contains("--outdated", StringComparer.Ordinal);

    /// <summary>
    /// The root solution: one .slnx wins over one .sln. Two of the same kind is an error. .slnf and .slnLaunch are ignored.
    /// Returns the file name, or null when the root has no solution.
    /// </summary>
    public static string? SelectSolution(string root)
    {
        var slnx = SolutionsOfKind(root, ".slnx");
        var sln = SolutionsOfKind(root, ".sln");
        if (slnx.Count > 1 || sln.Count > 1)
        {
            throw new InvalidOperationException(Strings.Format("TwoSolutions", root));
        }

        return slnx.FirstOrDefault() ?? sln.FirstOrDefault();
    }

    private static bool HasTwoSolutions(string root) =>
        SolutionsOfKind(root, ".slnx").Count > 1 || SolutionsOfKind(root, ".sln").Count > 1;

    private static List<string> SolutionsOfKind(string root, string extension) =>
        Directory.EnumerateFiles(root, "*" + extension, SearchOption.TopDirectoryOnly)
            .Where(f => string.Equals(Path.GetExtension(f), extension, StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileName)
            .Select(f => f!)
            .ToList();

    /// <summary>Parses the <c>gate</c> code block of a full-gate reference file.</summary>
    public static IReadOnlyList<GateStep> FromReference(string markdown)
    {
        var steps = new List<GateStep>();
        var inBlock = false;
        string? covers = null;
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (!inBlock)
            {
                inBlock = line == "```gate";
                continue;
            }

            if (line == "```")
            {
                break;
            }

            if (line.StartsWith(CoversPrefix, StringComparison.Ordinal))
            {
                covers = line[CoversPrefix.Length..].Trim();
                continue;
            }

            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = SplitArguments(line);
            var allowFailure = parts[0] == "!";
            if (allowFailure)
            {
                parts = parts[1..];
            }

            steps.Add(new GateStep(string.Join(" ", parts), parts[0], parts[1..], allowFailure, Covers: covers));
            covers = null;
        }

        if (steps.Count == 0)
        {
            throw new InvalidOperationException(Strings.Format("MissingGateBlock", ReferencePath));
        }

        return steps;
    }

    /// <summary>Splits a gate line on spaces. Text inside double quotes stays one argument and the quotes are dropped.</summary>
    internal static string[] SplitArguments(string line)
    {
        var parts = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        var started = false;
        foreach (var c in line)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                started = true;
            }
            else if (c == ' ' && !inQuotes)
            {
                if (started)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                    started = false;
                }
            }
            else
            {
                current.Append(c);
                started = true;
            }
        }

        if (started)
        {
            parts.Add(current.ToString());
        }

        return [.. parts];
    }

    /// <summary>Stack detection from root files. Solutions, package.json, Python, Go and Cargo.</summary>
    public static IReadOnlyList<GateStep> DetectStack(string root, IReadOnlyList<string>? excluded = null)
    {
        var steps = StackSteps(root, excluded);
        if (steps.Count == 0)
        {
            throw new InvalidOperationException(Strings.Format("NoKnownStack", ReferencePath));
        }

        return steps;
    }

    /// <summary>The stack steps for one folder. Empty when the folder has no known stack (submodules may have none).</summary>
    internal static IReadOnlyList<GateStep> StackSteps(string root, IReadOnlyList<string>? excluded = null)
    {
        var steps = new List<GateStep>();

        // Opted out with two solutions: there is nothing to select, so each solution gets the dotnet verbs.
        var each = HasTwoSolutions(root) && !GateRepoOptions.Read(root).PackageUpdates;
        if (each)
        {
            steps.AddRange(PerSolutionSteps(root));
        }

        if (!each && SelectSolution(root) is { } sln)
        {
            // Package update first, then clean, then build with warnings as errors so every notice, warning and error shows up and fails the gate.
            // Then analyzers (lint) and a format check that writes nothing, and run all tests.
            // Visual Studio's Code Cleanup profile is IDE-only; it runs through the IDE tools, not this list.
            steps.Add(PackageUpdateStep(sln, excluded ?? []));
            steps.Add(new GateStep("dotnet clean", "dotnet", ["clean", sln, "-c", "Release"]));
            steps.Add(new GateStep("dotnet build", "dotnet", ["build", sln, "-c", "Release", "--no-incremental", "-warnaserror"]));
            steps.Add(new GateStep("dotnet lint", "dotnet", ["format", "analyzers", sln, "--verify-no-changes"]));
            steps.Add(new GateStep("dotnet format", "dotnet", ["format", sln, "--verify-no-changes"]));
            steps.Add(new GateStep("dotnet test", "dotnet", ["test", sln, "-c", "Release"]));
        }

        var packageJson = Path.Combine(root, "package.json");
        if (File.Exists(packageJson))
        {
            steps.Add(new GateStep("npm ci", "npm", ["ci"]));
            steps.Add(new GateStep("npm outdated", "npm", ["outdated"], AllowFailure: true));
            foreach (var script in ScriptsIn(packageJson).Where(s => s is "check" or "lint" or "build" or "test"))
            {
                steps.Add(new GateStep($"npm run {script}", "npm", ["run", script]));
            }
        }

        if (File.Exists(Path.Combine(root, "pyproject.toml")) || File.Exists(Path.Combine(root, "requirements.txt")))
        {
            steps.Add(new GateStep("pip outdated", "pip", ["list", "--outdated"], AllowFailure: true));
            steps.Add(new GateStep("pytest", "pytest", []));
        }

        if (File.Exists(Path.Combine(root, "go.mod")))
        {
            steps.Add(new GateStep("go vet", "go", ["vet", "./..."]));
            steps.Add(new GateStep("go build", "go", ["build", "./..."]));
            steps.Add(new GateStep("go test", "go", ["test", "./..."]));
        }

        if (File.Exists(Path.Combine(root, "Cargo.toml")))
        {
            steps.Add(new GateStep("cargo build", "cargo", ["build"]));
            steps.Add(new GateStep("cargo test", "cargo", ["test"]));
        }

        return steps;
    }

    internal static IEnumerable<string> ScriptsIn(string packageJson)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(packageJson));
        return doc.RootElement.TryGetProperty("scripts", out var scripts)
            ? scripts.EnumerateObject().Select(p => p.Name).ToList()
            : [];
    }
}

/// <summary>
/// Submodule folders from each <c>.gitmodules</c>, nested ones included. A folder counts only when it exists on disk and
/// its URL has not been seen; paths are root-relative with forward slashes.
/// </summary>
public static class GateSubmodules
{
    private const int MaxDepth = 10;

    public static IReadOnlyList<string> Discover(string root)
    {
        var found = new List<string>();
        Walk(root, string.Empty, found, new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0);
        return found;
    }

    /// <summary>Every listed submodule folder on disk, two paths with one URL included. These are what a parent excludes.</summary>
    public static IReadOnlyList<string> AllPaths(string root)
    {
        var found = new List<string>();
        Walk(root, string.Empty, found, null, 0);
        return found;
    }

    private static void Walk(string root, string prefix, List<string> found, HashSet<string>? urls, int depth)
    {
        var file = Path.Combine(root, prefix.Replace('/', Path.DirectorySeparatorChar), ".gitmodules");
        if (depth >= MaxDepth || !File.Exists(file))
        {
            return;
        }

        foreach (var (path, url) in Entries(File.ReadAllLines(file)))
        {
            var relative = Normalize(prefix.Length == 0 ? path : prefix + "/" + path);
            if (relative.Length == 0 || !Directory.Exists(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar))) || (urls is not null && !urls.Add(url.Trim().TrimEnd('/'))))
            {
                continue;
            }

            found.Add(relative);
            Walk(root, relative, found, urls, depth + 1);
        }
    }

    private static IEnumerable<(string Path, string Url)> Entries(string[] lines)
    {
        string? path = null;
        string? url = null;
        foreach (var raw in lines.Append("[end]"))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                if (path is not null)
                {
                    yield return (Normalize(path), url ?? string.Empty);
                }

                path = null;
                url = null;
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq < 0)
            {
                continue;
            }

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (key == "path")
            {
                path = value;
            }
            else if (key == "url")
            {
                url = value;
            }
        }
    }

    /// <summary>Forward slashes, no leading ./ and no trailing slash. Used for submodule paths and the excluded list.</summary>
    internal static string Normalize(string path)
    {
        var text = path.Trim().Replace('\\', '/');
        while (text.StartsWith("./", StringComparison.Ordinal))
        {
            text = text[2..];
        }

        return text.Trim('/');
    }
}

/// <summary>
/// The gate keys read from <c>.aidevhelpers/repo-rules.json</c>: <c>packageUpdates</c> (default on) and <c>protectedBranches</c>
/// (dev and main are always protected, wip is not; the key adds entries). Unparsable JSON, a non-array protectedBranches and a non-string entry throw.
/// A non-boolean packageUpdates is treated as on and reported as a warning.
/// </summary>
public sealed record GateRepoOptions(bool PackageUpdates, IReadOnlyList<string> ProtectedBranches, IReadOnlyList<string> ExcludedSubmodules)
{
    public static readonly IReadOnlyList<string> AlwaysProtected = ["dev", "main"];

    public static GateRepoOptions Read(string root, List<string>? warnings = null)
    {
        var file = Path.Combine(root, ".aidevhelpers", "repo-rules.json");
        if (!File.Exists(file))
        {
            return new GateRepoOptions(true, AlwaysProtected, []);
        }

        var lenient = new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true };
        System.Text.Json.Nodes.JsonObject obj;
        try
        {
            obj = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file), documentOptions: lenient) as System.Text.Json.Nodes.JsonObject
                ?? throw new InvalidOperationException(Strings.Format("RepoRulesUnreadable", file));
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new InvalidOperationException(Strings.Format("RepoRulesUnreadable", file), ex);
        }

        var packageUpdates = true;
        if (obj["packageUpdates"] is { } flag)
        {
            if (flag is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<bool>(out var on))
            {
                packageUpdates = on;
            }
            else
            {
                warnings?.Add(Strings.Format("PackageUpdatesNotBoolean", file));
            }
        }

        var protectedBranches = new List<string>(AlwaysProtected);
        if (obj["protectedBranches"] is { } list)
        {
            if (list is not System.Text.Json.Nodes.JsonArray array)
            {
                throw new InvalidOperationException(Strings.Format("ProtectedBranchesInvalid", file));
            }

            foreach (var item in array)
            {
                if (item is not System.Text.Json.Nodes.JsonValue text || !text.TryGetValue<string>(out var pattern) || string.IsNullOrWhiteSpace(pattern))
                {
                    throw new InvalidOperationException(Strings.Format("ProtectedBranchesInvalid", file));
                }

                protectedBranches.Add(pattern.Trim());
            }
        }

        var excluded = new List<string>();
        if (obj.ContainsKey("gateExcludeSubmodules"))
        {
            if (obj["gateExcludeSubmodules"] is not System.Text.Json.Nodes.JsonArray excludeArray)
            {
                throw new InvalidOperationException(Strings.Format("GateExcludeInvalid", file));
            }

            foreach (var item in excludeArray)
            {
                if (item is not System.Text.Json.Nodes.JsonValue text || !text.TryGetValue<string>(out var folder) || string.IsNullOrWhiteSpace(folder))
                {
                    throw new InvalidOperationException(Strings.Format("GateExcludeInvalid", file));
                }

                excluded.Add(GateSubmodules.Normalize(folder));
            }
        }

        return new GateRepoOptions(packageUpdates, protectedBranches, excluded);
    }

    /// <summary>True for a detached HEAD (null) or a branch matching a protected entry. '*' matches within one path segment only.</summary>
    public bool IsProtected(string? branch) =>
        branch is null || ProtectedBranches.Any(pattern => BranchMatches(pattern, branch));

    // Segment-bound, unlike AiDevHelpers.Common's RepoRulesFile.BranchMatches: release/* must not match release/1/x.
    private static bool BranchMatches(string pattern, string branch)
    {
        if (string.IsNullOrWhiteSpace(pattern) || string.IsNullOrWhiteSpace(branch))
        {
            return false;
        }

        var regex = "^" + System.Text.RegularExpressions.Regex.Escape(pattern.Trim()).Replace("\\*", "[^/]*") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(branch.Trim(), regex, System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }
}

/// <summary>What happened to one package in a PackageUpdate step. Skipped wrote nothing; Failed may have written partial files (unit 2 restores them).</summary>
public enum PackageApplyResult
{
    Applied,
    Skipped,
    Failed,
}

/// <summary>Plans and applies package updates for a PackageUpdate step. The real one is plan unit 2; tests fake it.</summary>
public interface IPackageUpdater
{
    /// <summary>The package ids to update, in the order they are applied.</summary>
    Task<IReadOnlyList<string>> PlanAsync(GateStep step, CancellationToken ct = default);

    /// <summary>Applies one package and nothing else.</summary>
    Task<PackageApply> ApplyAsync(GateStep step, string packageId, CancellationToken ct = default);

    /// <summary>Puts that package's files back and unstages them. Returns the files it restored.</summary>
    Task<IReadOnlyList<string>> RestoreAsync(GateStep step, string packageId, CancellationToken ct = default);
}

/// <summary>One apply: what happened, why, the version change, the files written and the projects that reference the package.</summary>
public sealed record PackageApply(
    PackageApplyResult Result,
    string? Reason = null,
    string OldVersion = "",
    string NewVersion = "",
    IReadOnlyList<string>? Files = null,
    IReadOnlyList<string>? Projects = null);

/// <summary>A package that is committed, with the step (and so the repo and solution) it came from.</summary>
public sealed record AppliedPackage(GateStep Step, string Id, PackageApply Change, string Sha);

/// <summary>The lite commit's outcome in one repo: the commit made, if any, and anything the person should know.</summary>
public sealed record CommitResult(string Repo, bool Ok, string? Message = null, string? Sha = null, IReadOnlyList<string>? Notes = null);

/// <summary>The gate's git writes, all local. The real one is plan unit 3.</summary>
public interface ICommitter
{
    /// <summary>True when the repo has uncommitted changes outside excluded submodules.</summary>
    Task<bool> IsPendingAsync(string repo, CancellationToken ct = default);

    /// <summary>Commits the pending changes, submodules first. One result per repo.</summary>
    Task<IReadOnlyList<CommitResult>> CommitLiteAsync(string root, IReadOnlyList<string> skipPaths, CancellationToken ct = default);

    /// <summary>Commits one applied package in the repo that owns the solution and returns the new SHA.</summary>
    Task<string> CommitPackageAsync(GateStep step, string packageId, PackageApply change, CancellationToken ct = default);

    Task<string> HeadAsync(string repo, CancellationToken ct = default);

    /// <summary>Reverts a commit. Null when reverted; otherwise why not, with the attempt aborted.</summary>
    Task<string?> RevertAsync(string repo, string sha, CancellationToken ct = default);

    /// <summary>Why nothing may be committed in the repo (a merge, rebase, cherry-pick or revert in progress, unmerged files), or null.</summary>
    Task<string?> BlockedAsync(string repo, CancellationToken ct = default);
}

/// <summary>Runs the steps in order and stops at the first failure. Later steps are reported as skipped.</summary>
public static class GateRunner
{
    private static bool IsBuild(GateStep step) => step.Arguments.Contains("build", StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The package step's outcome. Abort means nothing more may run: a cancel, a failed restore or no updater. Halt means no later
    /// repo is updated: the package list or a commit failed, which the next repo would likely hit too.
    /// </summary>
    private sealed record UpdateOutcome(bool Passed, bool Abort, bool Halt, string Output);

    /// <summary>
    /// Applies each planned package in order and commits it before the next. A skipped package is reported and the loop goes on. A
    /// failed or throwing apply is restored and the loop goes on, with the step failed. A commit that threw after moving HEAD counts
    /// as applied.
    /// </summary>
    private static async Task<UpdateOutcome> UpdatePackagesAsync(GateStep step, string root, IPackageUpdater? updater, ICommitter? committer, List<AppliedPackage> applied, CancellationToken ct)
    {
        if (updater is null || committer is null)
        {
            return new UpdateOutcome(false, true, true, Strings.Get("UpdaterMissing"));
        }

        var repo = step.WorkingDirectory ?? root;
        var lines = new List<string>();
        var passed = true;
        var halt = false;
        UpdateOutcome Done(bool ok, bool abort) => new(ok, abort, abort || halt, string.Join(Environment.NewLine, lines));

        async Task<bool> RestoreAsync(string id)
        {
            try
            {
                var restored = await updater.RestoreAsync(step, id, CancellationToken.None);
                if (restored.Count > 0)
                {
                    lines.Add(Strings.Format("PackageRestored", id, string.Join(", ", restored)));
                }

                return true;
            }
            catch (Exception ex)
            {
                lines.Add(Strings.Format("RestoreFailed", id, ex.Message));
                return false;
            }
        }

        void Committed(string id, PackageApply change, string sha)
        {
            applied.Add(new AppliedPackage(step, id, change, sha));
            lines.Add(Strings.Format("PackageApplied", id, sha));
            if (step.WorkingDirectory is not null)
            {
                // A package commit never moves the superproject pointer; say which move is left to the person.
                lines.Add(Strings.Format("PinMoveNeeded", Path.GetRelativePath(root, repo).Replace('\\', '/')));
            }
        }

        if (await committer.BlockedAsync(repo, CancellationToken.None) is { } blocked)
        {
            lines.Add(blocked);
            return Done(false, true);
        }

        IReadOnlyList<string> ids;
        try
        {
            ids = await updater.PlanAsync(step, ct);
        }
        catch (OperationCanceledException)
        {
            lines.Add(Strings.Get("GateCancelled"));
            return Done(false, true);
        }
        catch (Exception ex)
        {
            lines.Add(Strings.Format("PackagePlanFailed", ex.Message));
            halt = true;
            return Done(false, false);
        }

        foreach (var id in ids)
        {
            if (ct.IsCancellationRequested)
            {
                lines.Add(Strings.Get("GateCancelled"));
                return Done(false, true);
            }

            PackageApply change;
            try
            {
                change = await updater.ApplyAsync(step, id, ct);
            }
            catch (OperationCanceledException)
            {
                await RestoreAsync(id);
                lines.Add(Strings.Get("GateCancelled"));
                return Done(false, true);
            }
            catch (Exception ex)
            {
                change = new PackageApply(PackageApplyResult.Failed, ex.Message);
            }

            if (change.Result == PackageApplyResult.Failed)
            {
                lines.Add((Strings.Format("PackageFailed", id) + " " + change.Reason).TrimEnd());
                passed = false;
                if (!await RestoreAsync(id))
                {
                    return Done(false, true);
                }

                continue;
            }

            if (change.Result == PackageApplyResult.Skipped)
            {
                lines.Add((Strings.Format("PackageSkipped", id) + " " + change.Reason).TrimEnd());
                continue;
            }

            string head;
            try
            {
                head = await committer.HeadAsync(repo, CancellationToken.None);
            }
            catch (Exception ex)
            {
                // Nothing is committed yet, so the files can be put back.
                lines.Add(Strings.Format("PackageFailed", id) + " " + ex.Message);
                return Done(false, !await RestoreAsync(id));
            }

            try
            {
                Committed(id, change, await committer.CommitPackageAsync(step, id, change, ct));
            }
            catch (Exception ex)
            {
                var cancelled = ex is OperationCanceledException;
                string now;
                try
                {
                    now = await committer.HeadAsync(repo, CancellationToken.None);
                }
                catch (Exception unreadable)
                {
                    // The commit may or may not exist, so the files are left as they are.
                    lines.Add(Strings.Format("HeadUnreadable", id, unreadable.Message));
                    return Done(false, true);
                }

                passed = false;
                halt = true;
                if (now != head)
                {
                    Committed(id, change, now);
                    if (cancelled)
                    {
                        return Done(false, true);
                    }

                    continue;
                }

                lines.Add(Strings.Format("PackageFailed", id));
                var restored = await RestoreAsync(id);
                return Done(false, cancelled || !restored);
            }
        }

        return Done(passed, false);
    }

    /// <summary>
    /// Runs the steps in order. A VerifyAfterUpdate step runs after the package loop: with nothing applied it runs nothing; otherwise
    /// <paramref name="expandVerify"/> gives the steps for the applied package ids, and they run in its place.
    /// </summary>
    public static async Task<IReadOnlyList<GateStepResult>> RunAsync(
        IReadOnlyList<GateStep> steps,
        string root,
        IGateRunner runner,
        CancellationToken ct = default,
        IPackageUpdater? updater = null,
        ICommitter? committer = null,
        Func<IReadOnlyList<AppliedPackage>, IReadOnlyList<GateStep>>? expandVerify = null,
        IGateToolRunner? toolRunner = null)
    {
        var results = new List<GateStepResult>();
        var queue = steps.ToList();
        var applied = new List<AppliedPackage>();
        var stopped = false;
        var updateFailed = false;
        var updatesHalted = false;
        var checksFailed = false;
        var noRevert = false;
        for (var i = 0; i < queue.Count; i++)
        {
            var step = queue[i];
            var command = step.CommandText;
            // After a halted update no later package is applied, but the packages already committed are still checked.
            if (stopped || (updatesHalted && step.Kind == GateStepKind.PackageUpdate))
            {
                results.Add(new GateStepResult(step.Name, command.Trim(), Passed: false, Skipped: true, ExitCode: -1, Output: string.Empty));
                continue;
            }

            if (ct.IsCancellationRequested)
            {
                results.Add(new GateStepResult(step.Name, command.Trim(), Passed: false, Skipped: false, ExitCode: 1, Output: Strings.Get("GateCancelled")));
                stopped = true;
                continue;
            }

            if (step.Kind == GateStepKind.PackageUpdate)
            {
                var update = await UpdatePackagesAsync(step, root, updater, committer, applied, ct);
                results.Add(new GateStepResult(step.Name, command.Trim(), update.Passed, Skipped: false, ExitCode: update.Passed ? 0 : 1, Output: update.Output));
                updateFailed |= !update.Passed;
                updatesHalted |= update.Halt;
                noRevert |= update.Abort;

                // Once no more packages can be applied, a failed update with nothing applied ends the run.
                var last = updatesHalted || queue.FindIndex(i + 1, s => s.Kind == GateStepKind.PackageUpdate) < 0;
                stopped = update.Abort || (updateFailed && last && applied.Count == 0);

                // Lite: the checks that ran before the update run again, ahead of the verify step.
                var verify = queue.FindIndex(i + 1, s => s.Kind == GateStepKind.VerifyAfterUpdate);
                if (updateFailed && last && !stopped && verify >= 0)
                {
                    queue.InsertRange(verify, steps
                        .TakeWhile(s => s.Kind != GateStepKind.PackageUpdate)
                        .Where(s => s.Kind is GateStepKind.Command or GateStepKind.Tool));
                }

                continue;
            }

            if (step.Kind == GateStepKind.VerifyAfterUpdate)
            {
                if (applied.Count == 0)
                {
                    results.Add(new GateStepResult(step.Name, command.Trim(), Passed: true, Skipped: false, ExitCode: 0, Output: Strings.Get("VerifyNothingApplied")));
                    continue;
                }

                if (expandVerify is null)
                {
                    results.Add(new GateStepResult(step.Name, command.Trim(), Passed: false, Skipped: false, ExitCode: 1, Output: Strings.Get("VerifyNeedsExpander")));
                    stopped = true;
                    continue;
                }

                IReadOnlyList<GateStep> expanded;
                try
                {
                    expanded = expandVerify(applied);
                }
                catch (Exception ex)
                {
                    results.Add(new GateStepResult(step.Name, command.Trim(), Passed: false, Skipped: false, ExitCode: 1, Output: ex.Message));
                    stopped = noRevert = true;
                    continue;
                }

                queue.InsertRange(i + 1, expanded);
                results.Add(new GateStepResult(step.Name, command.Trim(), Passed: true, Skipped: false, ExitCode: 0, Output: Strings.Format("VerifyExpanded", expanded.Count)));
                continue;
            }

            var run = await RunCheckAsync(step, root, runner, toolRunner, applied.Count > 0, ct);
            results.Add(run.Result);
            if (!run.Result.Passed)
            {
                stopped = true;
                checksFailed = true;
                noRevert |= run.Broke;
            }
        }

        if (applied.Count == 0 || committer is null)
        {
            return results;
        }

        if (checksFailed && !noRevert && !ct.IsCancellationRequested)
        {
            await RevertAsync();
        }
        else if (noRevert || ct.IsCancellationRequested)
        {
            // Nothing is reverted after an abort; the commits that stay are listed with their undo commands.
            results.Add(Note(false, applied.Select(Kept)));
        }

        return results;

        static string Kept(AppliedPackage package) => Strings.Format("PackageApplied", package.Id, package.Sha);

        static GateStepResult Note(bool ok, IEnumerable<string> lines)
        {
            var name = Strings.Get("RevertStepName");
            return new GateStepResult(name, name, ok, Skipped: false, ExitCode: ok ? 0 : 1, Output: string.Join(Environment.NewLine, lines));
        }

        // Takes the package commits out newest first, checking again after each, until the checks pass or none is left.
        async Task RevertAsync()
        {
            var remaining = applied.ToList();
            IReadOnlyList<GateStep> checks;
            try
            {
                // Built once, from the plan and every applied package: the same checks after each revert, with no new update.
                checks =
                [
                    .. steps.Where(s => s.Kind is GateStepKind.Command or GateStepKind.Tool),
                    .. steps.Any(s => s.Kind == GateStepKind.VerifyAfterUpdate) && expandVerify is not null ? expandVerify(applied) : [],
                ];
            }
            catch (Exception ex)
            {
                results.Add(Note(false, [ex.Message, .. remaining.Select(Kept)]));
                return;
            }

            while (remaining.Count > 0)
            {
                var package = remaining[^1];
                var repo = package.Step.WorkingDirectory ?? root;
                string? error;
                try
                {
                    // A revert or merge the person started meanwhile is theirs: never abort it.
                    error = await committer.BlockedAsync(repo, CancellationToken.None)
                        ?? await committer.RevertAsync(repo, package.Sha, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }

                if (error is not null)
                {
                    results.Add(Note(false, [Strings.Format("RevertFailed", package.Id, package.Sha, error), .. remaining.Select(Kept)]));
                    return;
                }

                remaining.RemoveAt(remaining.Count - 1);
                results.Add(Note(true, [Strings.Format("PackageReverted", package.Id, package.Sha)]));
                var green = true;
                foreach (var check in checks)
                {
                    if (ct.IsCancellationRequested)
                    {
                        results.Add(Note(false, [Strings.Get("GateCancelled"), .. remaining.Select(Kept)]));
                        return;
                    }

                    var run = await RunCheckAsync(check, root, runner, toolRunner, true, ct);
                    results.Add(run.Result with { Name = Strings.Format("AfterRevert", run.Result.Name, package.Sha) });
                    if (run.Broke)
                    {
                        results.Add(Note(false, remaining.Select(Kept)));
                        return;
                    }

                    if (!run.Result.Passed)
                    {
                        green = false;
                        break;
                    }
                }

                if (green)
                {
                    return;
                }
            }

            results.Add(Note(false, [Strings.Get("StillFailingAfterReverts")]));
        }
    }

    /// <summary>
    /// Runs a check, and runs it a second time when it fails with packages committed, so one flaky failure reverts nothing. A dotnet
    /// build or test is rebuilt first: an incremental build keeps a half-written output and would fail the same way.
    /// </summary>
    private static async Task<(GateStepResult Result, bool Broke)> RunCheckAsync(
        GateStep step, string root, IGateRunner runner, IGateToolRunner? toolRunner, bool committed, CancellationToken ct)
    {
        var run = await RunStepAsync(step, root, runner, toolRunner, committed, ct);
        if (run.Result.Passed || run.Broke || !committed)
        {
            return run;
        }

        if (Rebuild(step) is { } rebuild)
        {
            // Its verdict does not matter: the check below gives it.
            var built = await RunStepAsync(rebuild, root, runner, toolRunner, true, ct);
            if (built.Broke)
            {
                return run;
            }
        }

        return await RunStepAsync(step, root, runner, toolRunner, true, ct);
    }

    private static GateStep? Rebuild(GateStep step)
    {
        var args = step.Arguments.ToList();
        if (step.Kind != GateStepKind.Command || step.Tool != "dotnet" || args.Count == 0 || args[0] is not ("build" or "test"))
        {
            return null;
        }

        var project = args.Find(a => a.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            || a.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
            || a.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase));
        if (project is null)
        {
            return null;
        }

        var configuration = args.IndexOf("-c");
        string[] config = configuration >= 0 && configuration + 1 < args.Count ? ["-c", args[configuration + 1]] : [];
        var properties = args.Where(a => a.StartsWith("-p:", StringComparison.OrdinalIgnoreCase) || a.StartsWith("/p:", StringComparison.OrdinalIgnoreCase));
        return step with { Arguments = ["build", .. config, "--no-incremental", "-m:1", .. properties, project] };
    }

    /// <summary>
    /// Runs one command or tool step. Broke means the step never gave a verdict: it was cancelled, or, once packages are
    /// committed, its runner threw (before that the throw goes to the caller).
    /// </summary>
    private static async Task<(GateStepResult Result, bool Broke)> RunStepAsync(
        GateStep step, string root, IGateRunner runner, IGateToolRunner? toolRunner, bool committed, CancellationToken ct)
    {
        var command = step.CommandText.Trim();
        var isTool = step.Kind == GateStepKind.Tool && toolRunner is not null;
        if (!isTool && step.Kind != GateStepKind.Command)
        {
            throw new InvalidOperationException(Strings.Format("StepKindNotRunnable", step.Kind));
        }

        var folder = step.WorkingDirectory ?? root;
        GateStepResult Broken(string why) => new(step.Name, command, Passed: false, Skipped: false, ExitCode: 1, Output: why);
        try
        {
            if (isTool)
            {
                var reply = await toolRunner!.RunAsync(step, folder, ct);
                var verdict = ToolStepVerdict.Passed(step.Tool, reply);
                return (new(step.Name, command, verdict, Skipped: false, ExitCode: verdict ? 0 : 1, Output: reply), false);
            }

            var (code, rawOutput) = await runner.RunAsync(step, folder, ct);
            var output = IsBuild(step) ? BuildSummary.Of(rawOutput) + rawOutput : rawOutput;
            return (new(step.Name, command, code == 0 || step.AllowFailure, Skipped: false, code, output), false);
        }
        catch (OperationCanceledException)
        {
            return (Broken(Strings.Get("GateCancelled")), true);
        }
        catch (Exception ex) when (committed)
        {
            return (Broken(ex.Message), true);
        }
    }
}

/// <summary>One gate run: plan, then the lite commit of pending changes, then the steps.</summary>
public static class Gate
{
    public static async Task<IReadOnlyList<GateStepResult>> RunAsync(
        string root,
        GateMode mode,
        Func<CancellationToken, Task<IReadOnlyList<string>>> changedFiles,
        IGateRunner runner,
        ICommitter committer,
        IPackageUpdater? updater = null,
        IGateToolRunner? toolRunner = null,
        List<string>? warnings = null,
        string? msbuild = null,
        CancellationToken ct = default,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<string>>>? affectedTests = null)
    {
        // Planned first, from the working tree as it is: the changed files are read before the commit moves HEAD. A provider that
        // fails throws here, before anything is committed.
        IReadOnlyList<GateStep> steps;
        if (mode == GateMode.Lite)
        {
            var changed = await changedFiles(ct);
            var affected = affectedTests is null ? [] : await affectedTests(changed, ct);
            steps = LitePlanner.Plan(root, changed, affected, warnings, msbuild);
        }
        else
        {
            steps = await SkipDirtyUpdatesAsync(root, GatePlanner.Plan(root, warnings), committer, warnings, ct);
        }

        var options = GateRepoOptions.Read(root);
        GateStepResult? committed = null;
        if (mode == GateMode.Lite && !GitHead.IsProtected(root, options) && await committer.IsPendingAsync(root, ct))
        {
            var guarded = GateSubmodules.AllPaths(root)
                .Where(s => GitHead.IsProtected(Path.Combine(root, s.Replace('/', Path.DirectorySeparatorChar)), options))
                .ToList();
            foreach (var submodule in guarded)
            {
                if (await committer.IsPendingAsync(Path.Combine(root, submodule.Replace('/', Path.DirectorySeparatorChar)), ct))
                {
                    warnings?.Add(Strings.Format("SubmoduleNotCommitted", submodule));
                }
            }

            var skip = options.ExcludedSubmodules.Concat(guarded).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var name = Strings.Get("LiteCommitStepName");
            GateStepResult Report(bool ok, IEnumerable<string> lines) =>
                new(name, name, ok, Skipped: false, ExitCode: ok ? 0 : 1, Output: string.Join(Environment.NewLine, lines));
            IReadOnlyList<CommitResult> commits;
            try
            {
                commits = await committer.CommitLiteAsync(root, skip, ct);
            }
            catch (OperationCanceledException)
            {
                return [Report(false, [Strings.Get("GateCancelled")])];
            }
            catch (Exception ex)
            {
                return [Report(false, [ex.Message])];
            }

            var report = new List<string>();
            foreach (var commit in commits)
            {
                if (commit.Sha is not null)
                {
                    report.Add(Strings.Format("LiteCommitted", commit.Repo, commit.Sha));
                }

                if (!commit.Ok)
                {
                    report.Add(commit.Repo + ": " + commit.Message);
                }

                report.AddRange(commit.Notes ?? []);
            }

            var ok = commits.All(c => c.Ok);
            if (!ok)
            {
                return [Report(false, report)];
            }

            committed = report.Count > 0 ? Report(true, report) : null;
        }

        if (steps.Count == 0)
        {
            var nothing = Strings.Get("NothingToRunStepName");
            var none = new GateStepResult(nothing, nothing, Passed: true, Skipped: false, ExitCode: 0, Output: Strings.Get("NothingToRun"));
            return committed is null ? [none] : [committed, none];
        }

        var results = await GateRunner.RunAsync(steps, root, runner, ct, updater, committer, applied => LitePlanner.VerifySteps(root, applied, msbuild), toolRunner);
        return committed is null ? results : [committed, .. results];
    }

    /// <summary>Full mode only: a repo with uncommitted changes is not updated, so a package commit never mixes with them.</summary>
    private static async Task<IReadOnlyList<GateStep>> SkipDirtyUpdatesAsync(string root, IReadOnlyList<GateStep> steps, ICommitter committer, List<string>? warnings, CancellationToken ct)
    {
        var kept = new List<GateStep>();
        foreach (var step in steps)
        {
            var repo = step.WorkingDirectory ?? root;
            if (step.Kind == GateStepKind.PackageUpdate && await committer.IsPendingAsync(repo, ct))
            {
                warnings?.Add(Strings.Format("DirtyTreeUpdateSkipped", Path.GetRelativePath(root, repo).Replace('\\', '/')));
                continue;
            }

            kept.Add(step);
        }

        return kept;
    }
}

/// <summary>The kind of one lite line.</summary>
public enum LiteLineKind
{
    Command,
    Tool,
}

/// <summary>
/// One line of the lite block: a command or a tool call, optionally run only when changed files match <c>Globs</c>, and optionally
/// repeated over changed items (<c>ForEachKind</c> with <c>Filters</c>). <c>Covers</c> is the verb and path from a '# covers:' line above it.
/// </summary>
public sealed record LiteLine(
    LiteLineKind Kind,
    string Tool,
    IReadOnlyList<string> Arguments,
    IReadOnlyList<string>? Globs,
    string? Covers,
    string? ForEachKind,
    IReadOnlyDictionary<string, string> Filters);

/// <summary>Parses the <c>```lite</c> block of lite-gate.md (plan unit 1). Expanding foreach lines over changed items is a later step.</summary>
public static class LiteGate
{
    public const string ReferencePath = ".claude/reference/lite-gate.md";

    // The grammar keyword that starts a condition. Not user-facing text.
    private const string IfChanged = "if changed";

    public static readonly IReadOnlySet<string> Tools = new HashSet<string>(StringComparer.Ordinal)
    {
        "resx_check", "lint_check", "string_scan", "localization_sync_check", "project_audit", "test_affected", "run_tests",
    };

    public static readonly IReadOnlySet<string> ForEachKinds = new HashSet<string>(StringComparer.Ordinal) { "project", "test-project", "file" };

    private static readonly string[] FilterKeys = ["path", "has", "include", "exclude"];

    public static IReadOnlyList<LiteLine> Parse(string markdown)
    {
        var lines = new List<LiteLine>();
        var inBlock = false;
        var closed = false;
        string? covers = null;
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (!inBlock)
            {
                inBlock = line == "```lite";
                continue;
            }

            if (line == "```")
            {
                closed = true;
                break;
            }

            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("# covers:", StringComparison.Ordinal))
            {
                covers = line["# covers:".Length..].Trim();
                continue;
            }

            if (line.StartsWith('#'))
            {
                continue;
            }

            lines.Add(ParseLine(line, covers));
            covers = null;
        }

        if (!inBlock || !closed || lines.Count == 0)
        {
            throw Invalid("(block)", Strings.Get("LiteBlockRules"));
        }

        return lines;
    }

    private static LiteLine ParseLine(string line, string? covers)
    {
        IReadOnlyList<string>? globs = null;
        var text = line;
        if (text.StartsWith(IfChanged + ":", StringComparison.Ordinal))
        {
            throw Invalid(line, Strings.Get("LiteIfChangedInvalid"));
        }

        if (text.StartsWith(IfChanged + " ", StringComparison.Ordinal))
        {
            // The globs are one comma list with no spaces, followed by a colon, so the first colon ends them.
            var start = IfChanged.Length + 1;
            var colon = text.IndexOf(':', start);
            var globText = colon < 0 ? string.Empty : text[start..colon];
            if (colon < 0 || globText.Length == 0 || globText.Any(char.IsWhiteSpace))
            {
                throw Invalid(line, Strings.Get("LiteIfChangedInvalid"));
            }

            globs = globText.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            text = text[(colon + 1)..].Trim();
        }

        return text.StartsWith("foreach ", StringComparison.Ordinal)
            ? ParseForEach(line, text, globs, covers)
            : ParseBody(line, text, globs, covers, null, new Dictionary<string, string>(StringComparer.Ordinal));
    }

    private static LiteLine ParseForEach(string line, string text, IReadOnlyList<string>? globs, string? covers)
    {
        var parts = GatePlanner.SplitArguments(text);
        if (parts.Length < 3 || !ForEachKinds.Contains(parts[1]))
        {
            throw Invalid(line, Strings.Get("LiteForEachKind"));
        }

        var filters = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 2;
        while (i < parts.Length && IsFilter(parts[i]))
        {
            var eq = parts[i].IndexOf('=');
            filters[parts[i][..eq]] = parts[i][(eq + 1)..];
            i++;
        }

        if (i >= parts.Length)
        {
            throw Invalid(line, Strings.Get("LiteForEachBody"));
        }

        return ParseBody(line, string.Join(" ", parts[i..]), globs, covers, parts[1], filters);
    }

    private static bool IsFilter(string token)
    {
        var eq = token.IndexOf('=');
        return eq > 0 && FilterKeys.Contains(token[..eq]);
    }

    private static LiteLine ParseBody(string line, string text, IReadOnlyList<string>? globs, string? covers, string? forEachKind, IReadOnlyDictionary<string, string> filters)
    {
        if (text.StartsWith("tool:", StringComparison.Ordinal))
        {
            var parts = GatePlanner.SplitArguments(text["tool:".Length..].Trim());
            if (parts.Length == 0 || !Tools.Contains(parts[0]))
            {
                throw Invalid(line, Strings.Get("LiteUnknownTool"));
            }

            return new LiteLine(LiteLineKind.Tool, parts[0], parts[1..], globs, covers, forEachKind, filters);
        }

        var command = GatePlanner.SplitArguments(text);
        if (command.Length == 0)
        {
            throw Invalid(line, Strings.Get("LiteEmptyCommand"));
        }

        return new LiteLine(LiteLineKind.Command, command[0], command[1..], globs, covers, forEachKind, filters);
    }

    private static InvalidOperationException Invalid(string line, string why) =>
        new(Strings.Format("LiteBlockInvalid", ReferencePath, why + ": " + line));
}

/// <summary>What the changed files are measured against (plan unit 1, base rules a to d).</summary>
public enum ChangedBase
{
    /// <summary>merge-base(HEAD, wip): a work branch cut from wip.</summary>
    MergeBaseWithWip,

    /// <summary>HEAD: the working tree against the commit it is on.</summary>
    Head,

    /// <summary>HEAD~1: a clean work branch without wip, so the last commit is what changed.</summary>
    PreviousCommit,

    /// <summary>The empty tree: no base at all, so every tracked file counts.</summary>
    EmptyTree,
}

public static class ChangedFilesBase
{
    /// <summary>
    /// The base rule. dev, main, a protected branch and a detached HEAD use HEAD. A work branch with wip uses merge-base with wip.
    /// wip itself, and a work branch without wip, use HEAD when dirty and HEAD~1 when clean. With no commits or no parent the base
    /// is the empty tree.
    /// </summary>
    public static ChangedBase Choose(string? branch, bool wipExists, bool dirty, bool hasHead, bool hasParent, bool isProtected = false)
    {
        if (!hasHead)
        {
            return ChangedBase.EmptyTree;
        }

        if (isProtected || branch is null or "dev" or "main")
        {
            return ChangedBase.Head;
        }

        if (wipExists && branch != "wip")
        {
            return ChangedBase.MergeBaseWithWip;
        }

        if (dirty)
        {
            return ChangedBase.Head;
        }

        return hasParent ? ChangedBase.PreviousCommit : ChangedBase.EmptyTree;
    }
}

/// <summary>Pure helpers for the lite block: globs, placeholders and the changed-item expansion (plan unit 1).</summary>
public static class LiteExpansion
{
    private static readonly string[] SelectAllFiles = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json", "nuget.config"];

    /// <summary>Replaces each {key} in the text with its value. Keys are case-sensitive; unknown placeholders are left as they are.</summary>
    public static string Substitute(string text, IReadOnlyDictionary<string, string> values)
    {
        foreach (var (key, value) in values)
        {
            text = text.Replace("{" + key + "}", value, StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>
    /// True when the path matches the glob. '**' crosses folders, '*' does not. A glob with no '/' matches the file name in any folder.
    /// </summary>
    public static bool GlobMatch(string glob, string path)
    {
        var p = path.Replace('\\', '/');
        var g = glob.Replace('\\', '/');
        if (!g.Contains('/'))
        {
            p = p[(p.LastIndexOf('/') + 1)..];
        }

        var regex = new System.Text.StringBuilder("^");
        for (var i = 0; i < g.Length; i++)
        {
            if (g[i] == '*' && i + 1 < g.Length && g[i + 1] == '*')
            {
                var slash = i + 2 < g.Length && g[i + 2] == '/';
                regex.Append(slash ? "(?:.*/)?" : ".*");
                i += slash ? 2 : 1;
            }
            else if (g[i] == '*')
            {
                regex.Append("[^/]*");
            }
            else if (g[i] == '?')
            {
                regex.Append("[^/]");
            }
            else
            {
                regex.Append(System.Text.RegularExpressions.Regex.Escape(g[i].ToString()));
            }
        }

        regex.Append('$');
        return System.Text.RegularExpressions.Regex.IsMatch(p, regex.ToString(), System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }

    /// <summary>True when any changed path matches any of the comma-separated globs.</summary>
    public static bool AnyMatch(IEnumerable<string> changed, string globs) =>
        changed.Any(file => globs.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(glob => GlobMatch(glob, file)));

    /// <summary>
    /// The projects that own the changed files: each file belongs to the nearest project above it. Changing a shared props, global.json
    /// or nuget.config selects every project under its folder. A file no project owns is left out.
    /// </summary>
    public static IReadOnlyList<string> OwnerProjects(IEnumerable<string> changed, IReadOnlyList<string> projects)
    {
        var owners = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in changed)
        {
            var file = raw.Replace('\\', '/');
            var folder = FolderOf(file);
            if (SelectAllFiles.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase))
            {
                foreach (var project in projects.Where(p => folder.Length == 0 || p.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)))
                {
                    owners.Add(project);
                }

                continue;
            }

            var owner = projects
                .Where(p => FolderOf(p) is var pf && (pf.Length == 0 || file.StartsWith(pf + "/", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(p => FolderOf(p).Length)
                .FirstOrDefault();
            if (owner is not null)
            {
                owners.Add(owner);
            }
        }

        return [.. owners];
    }

    /// <summary>The changed files that no project owns and that no shared props or global file selects. These are reported and ignored.</summary>
    public static IReadOnlyList<string> Unowned(IEnumerable<string> changed, IReadOnlyList<string> projects) =>
        changed
            .Select(raw => raw.Replace('\\', '/'))
            .Where(file => !SelectAllFiles.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase)
                && !projects.Any(p => FolderOf(p) is var pf && (pf.Length == 0 || file.StartsWith(pf + "/", StringComparison.OrdinalIgnoreCase))))
            .ToList();

    /// <summary>A test project references a test framework or is named *.Test or *.Tests.</summary>
    public static bool IsTestProject(string projectPath, string projectText)
    {
        var name = Path.GetFileNameWithoutExtension(projectPath);
        if (name.EndsWith(".Test", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return projectText.Contains("xunit", StringComparison.OrdinalIgnoreCase)
            || projectText.Contains("NUnit", StringComparison.OrdinalIgnoreCase)
            || projectText.Contains("MSTest", StringComparison.OrdinalIgnoreCase);
    }

    private static string FolderOf(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..slash];
    }
}

/// <summary>Turns parsed lite lines into steps for one run: conditions, then foreach expansion over changed items (plan unit 1).</summary>
public static class LitePlanner
{
    /// <param name="lines">The parsed lite block.</param>
    /// <param name="root">Repo root, substituted for {root}.</param>
    /// <param name="changed">Root-relative changed paths with forward slashes.</param>
    /// <param name="projects">Root-relative project paths (.csproj and .esproj).</param>
    /// <param name="contentOf">Project file text, used to tell test projects apart.</param>
    /// <param name="affectedTests">Test projects that reference a changed project (from the affected-tests provider).</param>
    /// <param name="allFiles">Every root-relative file, used by has=.</param>
    public static IReadOnlyList<GateStep> Expand(
        IReadOnlyList<LiteLine> lines,
        string root,
        IReadOnlyList<string> changed,
        IReadOnlyList<string> projects,
        Func<string, string> contentOf,
        IReadOnlyList<string> affectedTests,
        IReadOnlyList<string> allFiles,
        string? msbuild = null,
        IReadOnlyList<string>? excluded = null)
    {
        // foreach lines never reach into a submodule (each has its own lines); 'if changed' globs still see every path.
        var prefixes = (excluded ?? []).Select(e => e.TrimEnd('/') + "/").ToList();
        bool Own(string path) => !prefixes.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        var ownChanged = changed.Where(Own).ToList();
        var ownProjects = projects.Where(Own).ToList();
        var ownAffected = affectedTests.Where(Own).ToList();
        var existing = new HashSet<string>(allFiles, StringComparer.OrdinalIgnoreCase);

        // A project that a path= line of a kind matches is left out of that kind's unfiltered dotnet build and test lines.
        var claims = lines
            .Where(l => l.ForEachKind is not null && l.Filters.ContainsKey("path"))
            .Select(l => (Kind: l.ForEachKind!, Prefix: l.Filters["path"].TrimEnd('/') + "/"))
            .ToList();
        var steps = new List<GateStep>();
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["root"] = root };
        if (msbuild is not null)
        {
            values["msbuild"] = msbuild;
        }
        foreach (var line in lines)
        {
            if (line.Globs is not null && !LiteExpansion.AnyMatch(changed, string.Join(",", line.Globs)))
            {
                continue;
            }

            if (line.ForEachKind is null)
            {
                if (IsNpmPrefixLine(line) && !NpmLineApplies(line, changed, existing, contentOf))
                {
                    continue;
                }

                steps.Add(Make(line, values));
                continue;
            }

            var items = Items(line, ownChanged, ownProjects, contentOf, ownAffected, allFiles);
            if (line.ForEachKind == "file")
            {
                items = items.Where(existing.Contains);
            }
            else if (IsUnfilteredDotnetLine(line))
            {
                items = items.Where(i => !claims.Any(c => c.Kind == line.ForEachKind && i.StartsWith(c.Prefix, StringComparison.OrdinalIgnoreCase)));
            }

            foreach (var item in items)
            {
                // Tools get absolute paths; commands run in the root, so theirs stay relative.
                var folder = FolderOf(item);
                var tool = line.Kind == LiteLineKind.Tool;
                var path = tool ? Absolute(root, item) : item;
                var itemValues = new Dictionary<string, string>(values, StringComparer.Ordinal)
                {
                    ["file"] = path,
                    ["project"] = path,
                    ["projectdir"] = tool ? Absolute(root, folder) : folder.Length == 0 ? "." : folder,
                };
                steps.Add(Make(line, itemValues));
            }
        }

        return steps;
    }

    private static readonly string[] SkippedFolders = [".git", "bin", "obj", "node_modules", "TestResults"];

    private static bool IsNpmPrefixLine(LiteLine line) =>
        line.Kind == LiteLineKind.Command && line.Tool == "npm" && line.Arguments.Count > 1 && line.Arguments[0] == "--prefix";

    /// <summary>
    /// An 'npm --prefix' line runs when a changed file's nearest package.json is in that folder, and, for 'run', the script is in it.
    /// </summary>
    private static bool NpmLineApplies(LiteLine line, IReadOnlyList<string> changed, HashSet<string> files, Func<string, string> contentOf)
    {
        var prefix = line.Arguments[1].TrimEnd('/');
        var owned = changed.Any(file =>
        {
            for (var folder = FolderOf(file); ; folder = FolderOf(folder))
            {
                if (files.Contains(folder.Length == 0 ? "package.json" : folder + "/package.json"))
                {
                    return folder.Equals(prefix, StringComparison.OrdinalIgnoreCase);
                }

                if (folder.Length == 0)
                {
                    return false;
                }
            }
        });
        if (!owned || line.Arguments.Count < 4 || line.Arguments[2] != "run")
        {
            return owned;
        }

        try
        {
            using var doc = JsonDocument.Parse(contentOf(prefix + "/package.json"));
            return doc.RootElement.TryGetProperty("scripts", out var scripts) && scripts.TryGetProperty(line.Arguments[3], out _);
        }
        catch (JsonException)
        {
            // An unreadable package.json is left for npm to report.
            return true;
        }
    }

    private static bool IsUnfilteredDotnetLine(LiteLine line) =>
        line.Kind == LiteLineKind.Command && !line.Filters.ContainsKey("path") && line.Tool == "dotnet"
        && line.Arguments.Count > 0 && line.Arguments[0] is "build" or "test";

    private static string Absolute(string root, string relative) =>
        relative.Length == 0 ? root : Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>The dotnet lite lines used when a repo has no lite-gate.md. Each line's text is a resource.</summary>
    private static IReadOnlyList<string> DefaultLiteLines =>
    [
        Strings.Get("DefaultLiteLineBuild"),
        Strings.Get("DefaultLiteLineTest"),
    ];

    private static readonly string[] NpmScripts = ["build", "lint", "test"];

    /// <summary>
    /// The npm, pip, go and cargo steps when there is no lite block: each runs in the folder that owns a changed source file, which is
    /// the nearest one with that stack's marker file.
    /// </summary>
    private static IEnumerable<GateStep> DefaultStackSteps(string root, IReadOnlyList<string> changed, IReadOnlyList<string> files)
    {
        var existing = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> Owners(string[] markers, string[] globs)
        {
            var owners = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in changed.Where(f => globs.Any(g => LiteExpansion.GlobMatch(g, f))))
            {
                for (var folder = FolderOf(file); ; folder = FolderOf(folder))
                {
                    if (markers.Any(m => existing.Contains(folder.Length == 0 ? m : folder + "/" + m)))
                    {
                        owners.Add(folder);
                        break;
                    }

                    if (folder.Length == 0)
                    {
                        break;
                    }
                }
            }

            return owners;
        }

        GateStep In(string folder, string tool, params string[] args) =>
            new(string.Join(" ", args.Prepend(tool)), tool, args, WorkingDirectory: folder.Length == 0 ? null : Absolute(root, folder));

        foreach (var folder in Owners(["package.json"], ["*.ts", "*.js", "*.mjs", "tsconfig*.json", "package.json"]))
        {
            var scripts = GatePlanner.ScriptsIn(Path.Combine(Absolute(root, folder), "package.json")).ToList();
            foreach (var script in NpmScripts.Where(scripts.Contains))
            {
                yield return In(folder, "npm", "run", script);
            }
        }

        foreach (var folder in Owners(["pyproject.toml", "requirements.txt"], ["*.py", "requirements*.txt", "pyproject.toml"]))
        {
            yield return In(folder, "pytest");
        }

        foreach (var folder in Owners(["go.mod"], ["*.go", "go.mod", "go.sum"]))
        {
            yield return In(folder, "go", "build", "./...");
            yield return In(folder, "go", "test", "./...");
        }

        foreach (var folder in Owners(["Cargo.toml"], ["*.rs", "Cargo.toml", "Cargo.lock"]))
        {
            yield return In(folder, "cargo", "build");
            yield return In(folder, "cargo", "test");
        }
    }

    /// <summary>
    /// Plans the lite steps for a repo: reads its lite-gate.md block and expands it over the changed paths. Affected tests come from
    /// the caller (empty until the affected-tests provider is wired).
    /// </summary>
    public static IReadOnlyList<GateStep> Plan(string root, IReadOnlyList<string> changed, IReadOnlyList<string>? affectedTests = null, List<string>? warnings = null, string? msbuild = null)
    {
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException(Strings.Format("FolderNotFound", root));
        }

        var options = GateRepoOptions.Read(root, warnings);
        var excluded = options.ExcludedSubmodules.Select(f => f.TrimEnd('/') + "/").ToList();

        // An excluded submodule is not built, tested or updated, so nothing under it is a changed file or a project.
        bool Excluded(string path) => excluded.Any(p => (path + "/").StartsWith(p, StringComparison.OrdinalIgnoreCase));
        foreach (var folder in options.ExcludedSubmodules)
        {
            warnings?.Add(Strings.Format("SubmoduleExcluded", folder));
        }

        var all = FilesUnder(root).Where(f => !Excluded(f)).ToList();
        var normalized = changed.Select(c => c.Replace('\\', '/')).Where(c => !Excluded(c)).ToList();
        foreach (var unowned in LiteExpansion.Unowned(normalized, all.Where(IsProject).ToList()))
        {
            warnings?.Add(Strings.Format("UnownedChangedFile", unowned));
        }

        var submodules = GateSubmodules.AllPaths(root);
        var steps = LinesFor(root, normalized, all, affectedTests ?? [], submodules, warnings, msbuild).ToList();

        // Each submodule with changed files runs its own block or default lines, in its own folder.
        foreach (var folder in GateSubmodules.Discover(root).Where(f => !Excluded(f)))
        {
            var prefix = folder + "/";
            List<string> Under(IEnumerable<string> paths) =>
                paths.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(p => p[prefix.Length..]).ToList();
            var ownChanged = Under(normalized);
            if (ownChanged.Count == 0)
            {
                continue;
            }

            var directory = Absolute(root, folder);
            var own = SolutionCount(directory) > 1
                ? GatePlanner.PerSolutionSteps(directory)
                : LinesFor(directory, ownChanged, Under(all), Under(affectedTests ?? []), Under(submodules), null, msbuild);
            steps.AddRange(own.Select(s => s with { Name = folder + ": " + s.Name, WorkingDirectory = s.WorkingDirectory ?? directory }));
        }

        return WithPackageUpdate(root, steps, options, warnings);
    }

    private static bool IsProject(string path) =>
        path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".esproj", StringComparison.OrdinalIgnoreCase);

    private static int SolutionCount(string directory) =>
        Directory.EnumerateFiles(directory).Count(f => Path.GetExtension(f).ToLowerInvariant() is ".sln" or ".slnx");

    /// <summary>One repo's lite lines: its lite block, or with none the default lines.</summary>
    private static IReadOnlyList<GateStep> LinesFor(
        string root,
        IReadOnlyList<string> changed,
        IReadOnlyList<string> files,
        IReadOnlyList<string> affectedTests,
        IReadOnlyList<string> submodules,
        List<string>? warnings,
        string? msbuild)
    {
        var block = LiteBlockOf(root);
        if (block is null)
        {
            // No lite block: dotnet builds and tests the changed projects; the other stacks run in their owning folders.
            warnings?.Add(Strings.Format("LiteDefaultBlock", LiteGate.ReferencePath));
        }

        var lines = Expand(
            RequireMsBuild(LiteGate.Parse(block ?? DefaultBlock), msbuild),
            root,
            changed,
            files.Where(IsProject).ToList(),
            p => File.ReadAllText(Absolute(root, p)),
            affectedTests,
            files,
            msbuild,
            submodules);
        if (block is null)
        {
            var own = changed.Where(c => !submodules.Any(s => c.StartsWith(s + "/", StringComparison.OrdinalIgnoreCase))).ToList();
            lines = [.. lines, .. DefaultStackSteps(root, own, files)];
        }

        return lines;
    }

    private static string DefaultBlock => "```lite\n" + string.Join("\n", DefaultLiteLines) + "\n```\n";

    /// <summary>The repo's lite-gate.md when it has a lite fence; a missing or prose-only file gives null.</summary>
    private static string? LiteBlockOf(string root)
    {
        var file = Absolute(root, LiteGate.ReferencePath);
        var markdown = File.Exists(file) ? File.ReadAllText(file) : null;
        return markdown is not null && markdown.Split('\n').Any(l => l.Trim() == "```lite") ? markdown : null;
    }

    /// <summary>
    /// The build and test steps for the applied packages: in each updated repo, the referencing projects and the test projects that
    /// reach them; then, for submodule packages, the root projects that consume them.
    /// </summary>
    public static IReadOnlyList<GateStep> VerifySteps(string root, IReadOnlyList<AppliedPackage> applied, string? msbuild = null)
    {
        var rootPath = Path.GetFullPath(root);
        var steps = new List<GateStep>();
        if (applied.Count == 0)
        {
            return steps;
        }

        var submodules = GateSubmodules.Discover(rootPath);
        var all = FilesUnder(rootPath);
        var projects = all.Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToList();
        var references = projects.ToDictionary(p => p, p => ProjectReferences(rootPath, p), StringComparer.OrdinalIgnoreCase);
        bool InSubmodule(string p) => submodules.Any(s => p.StartsWith(s + "/", StringComparison.OrdinalIgnoreCase));
        bool IsTest(string p) => projects.Contains(p, StringComparer.OrdinalIgnoreCase) && LiteExpansion.IsTestProject(p, File.ReadAllText(Absolute(rootPath, p)));

        var checkedInRoot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var consumers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var repo in applied.GroupBy(a => Path.GetFullPath(a.Step.WorkingDirectory ?? rootPath), StringComparer.OrdinalIgnoreCase))
        {
            var folder = Path.GetRelativePath(rootPath, repo.Key).Replace('\\', '/');
            var prefix = folder == "." ? string.Empty : folder + "/";
            var named = repo.SelectMany(a => a.Change.Projects ?? []).Select(p => prefix + p.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var dependents = Dependents(named, references);
            var reached = dependents.Where(p => named.Contains(p) || IsTest(p)).ToList();
            if (prefix.Length == 0)
            {
                checkedInRoot.UnionWith(reached);
            }
            else
            {
                // A submodule's package can break the root projects that reference it.
                consumers.UnionWith(dependents.Where(p => !InSubmodule(p)));
            }

            steps.AddRange(StepsFor(rootPath, prefix, reached, all, submodules, msbuild));
        }

        consumers.ExceptWith(checkedInRoot);
        steps.AddRange(StepsFor(rootPath, string.Empty, consumers, all, submodules, msbuild));
        return steps;
    }

    /// <summary>The projects and every project that references one of them, directly or through others.</summary>
    private static HashSet<string> Dependents(IEnumerable<string> start, IReadOnlyDictionary<string, IReadOnlyList<string>> references)
    {
        var found = new HashSet<string>(start, StringComparer.OrdinalIgnoreCase);
        bool added;
        do
        {
            added = false;
            foreach (var (project, targets) in references)
            {
                added |= !found.Contains(project) && targets.Any(found.Contains) && found.Add(project);
            }
        }
        while (added);

        return found;
    }

    private static IReadOnlyList<string> ProjectReferences(string root, string project)
    {
        var folder = Path.GetDirectoryName(Absolute(root, project))!;
        return System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Absolute(root, project)), "<ProjectReference\\s+Include=\"([^\"]+)\"")
            .Select(m => Path.GetRelativePath(root, Path.GetFullPath(m.Groups[1].Value.Replace('\\', Path.DirectorySeparatorChar), folder)).Replace('\\', '/'))
            .ToList();
    }

    /// <summary>
    /// The dotnet and MSBuild foreach lines of one repo's lite block (or the default lines), over that repo's affected projects. A
    /// non-test project is built; a test project is tested.
    /// </summary>
    private static IEnumerable<GateStep> StepsFor(
        string root,
        string prefix,
        IReadOnlyCollection<string> affected,
        IReadOnlyList<string> all,
        IReadOnlyList<string> submodules,
        string? msbuild)
    {
        var folder = prefix.Length == 0 ? root : Absolute(root, prefix.TrimEnd('/'));
        bool Own(string p) => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && !submodules.Any(s => s.Length + 1 > prefix.Length && p.StartsWith(s + "/", StringComparison.OrdinalIgnoreCase));
        var projects = affected.Where(Own).Select(p => p[prefix.Length..]).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (projects.Count == 0)
        {
            return [];
        }

        var lines = LiteGate.Parse(LiteBlockOf(folder) ?? DefaultBlock)
            .Where(l => l.ForEachKind is "project" or "test-project" && l.Kind == LiteLineKind.Command)
            .Where(l => l.Tool == "{msbuild}" || (l.Tool == "dotnet" && l.Arguments.Count > 0 && l.Arguments[0] is "build" or "test"))
            .Select(l => l with { Globs = null })
            .ToList();
        var expanded = Expand(
            RequireMsBuild(lines, msbuild),
            folder,
            projects,
            projects,
            p => File.ReadAllText(Absolute(folder, p)),
            [],
            all.Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(f => f[prefix.Length..]).ToList(),
            msbuild);
        return prefix.Length == 0 ? expanded : expanded.Select(s => s with { WorkingDirectory = folder });
    }

    /// <summary>A line that names {msbuild} needs MSBuild.exe. A missing one is a plan error, before anything runs.</summary>
    private static IReadOnlyList<LiteLine> RequireMsBuild(IReadOnlyList<LiteLine> lines, string? msbuild)
    {
        var needs = lines.Any(l => l.Tool.Contains("{msbuild}", StringComparison.Ordinal) || l.Arguments.Any(a => a.Contains("{msbuild}", StringComparison.Ordinal)));
        if (needs && string.IsNullOrWhiteSpace(msbuild))
        {
            throw new InvalidOperationException(Strings.Get("MSBuildMissing"));
        }

        return lines;
    }

    /// <summary>Reads the first MSBuild.exe path from vswhere output. Null when there is none.</summary>
    public static string? MsBuildFromVswhere(string output) =>
        output.Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.Length > 0 && l.EndsWith("MSBuild.exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>The package update runs after the pre-update checks, when a solution is selected and the repo has not opted out.</summary>
    private static IReadOnlyList<GateStep> WithPackageUpdate(string root, IReadOnlyList<GateStep> lines, GateRepoOptions options, List<string>? warnings)
    {
        // The opt-out wins over the selector, so an opted-out repo with two solutions is not an error.
        if (!options.PackageUpdates)
        {
            return lines;
        }

        _ = GatePlanner.SelectSolution(root);
        var updates = GatePlanner.UpdateSteps(root, warnings)
            .Where(s => s.WorkingDirectory is null
                || !options.ExcludedSubmodules.Any(e => Path.GetFullPath(s.WorkingDirectory).Equals(Path.GetFullPath(Absolute(root, e.TrimEnd('/'))), StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (updates.Count == 0)
        {
            return lines;
        }

        if (GitHead.IsProtected(root, options))
        {
            warnings?.Add(Strings.Get("ProtectedSuperproject"));
            return lines;
        }

        var allowed = updates.Where(s =>
        {
            if (s.WorkingDirectory is null || !GitHead.IsProtected(s.WorkingDirectory, options))
            {
                return true;
            }

            warnings?.Add(Strings.Format("ProtectedSubmodule", Path.GetRelativePath(root, s.WorkingDirectory).Replace('\\', '/')));
            return false;
        }).ToList();
        if (allowed.Count == 0)
        {
            return lines;
        }

        var verifyName = Strings.Get("VerifyAfterUpdateStepName");
        return [.. lines, .. allowed, new GateStep(verifyName, verifyName, [], Kind: GateStepKind.VerifyAfterUpdate)];
    }

    private static List<string> FilesUnder(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !f.Split('/').Any(part => SkippedFolders.Contains(part, StringComparer.OrdinalIgnoreCase)))
            .ToList();

    private static IEnumerable<string> Items(LiteLine line, IReadOnlyList<string> changed, IReadOnlyList<string> projects, Func<string, string> contentOf, IReadOnlyList<string> affectedTests, IReadOnlyList<string> allFiles)
    {
        var filters = line.Filters;
        if (line.ForEachKind == "file")
        {
            return changed.Where(f =>
                (!filters.TryGetValue("include", out var include) || LiteExpansion.AnyMatch([f], include))
                && (!filters.TryGetValue("exclude", out var exclude) || !LiteExpansion.AnyMatch([f], exclude)));
        }

        var owners = LiteExpansion.OwnerProjects(changed, projects).AsEnumerable();
        if (line.ForEachKind == "test-project")
        {
            owners = owners.Concat(affectedTests).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        var selected = owners
            .Where(p => !p.EndsWith(".esproj", StringComparison.OrdinalIgnoreCase))
            .Where(p => LiteExpansion.IsTestProject(p, contentOf(p)) == (line.ForEachKind == "test-project"));

        if (filters.TryGetValue("path", out var path))
        {
            selected = selected.Where(p => p.StartsWith(path.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));
        }

        if (filters.TryGetValue("has", out var has))
        {
            selected = selected.Where(p => allFiles.Any(f => (FolderOf(p) is var folder && (folder.Length == 0 || f.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))) && LiteExpansion.GlobMatch(has, f)));
        }

        return selected.ToList();
    }

    private static GateStep Make(LiteLine line, IReadOnlyDictionary<string, string> values)
    {
        var tool = LiteExpansion.Substitute(line.Tool, values);
        var args = line.Arguments.Select(a => LiteExpansion.Substitute(a, values)).ToList();
        var kind = line.Kind == LiteLineKind.Tool ? GateStepKind.Tool : GateStepKind.Command;
        var name = string.Join(" ", new[] { tool }.Concat(args)).Trim();
        return new GateStep(name, tool, args, Kind: kind, Covers: line.Covers);
    }

    private static string FolderOf(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..slash];
    }
}

/// <summary>Reads a folder's checked-out branch from its git files, without running git.</summary>
internal static class GitHead
{
    private const string Ref = "ref: refs/heads/";

    /// <summary>
    /// True when the folder is a checkout on a protected branch or a detached HEAD. A folder with no git HEAD is not protected.
    /// </summary>
    public static bool IsProtected(string folder, GateRepoOptions options)
    {
        var dotGit = Path.Combine(folder, ".git");
        // A submodule or linked worktree has a .git file that points at its git folder.
        if (File.Exists(dotGit) && File.ReadAllText(dotGit).Trim() is var link && link.StartsWith("gitdir:", StringComparison.Ordinal))
        {
            dotGit = Path.GetFullPath(link["gitdir:".Length..].Trim(), folder);
        }

        var head = Path.Combine(dotGit, "HEAD");
        if (!File.Exists(head))
        {
            return false;
        }

        var text = File.ReadAllText(head).Trim();
        return !text.StartsWith(Ref, StringComparison.Ordinal) || options.IsProtected(text[Ref.Length..]);
    }
}

/// <summary>Counts the errors and warnings a build printed, per project, so the gate shows them grouped by project.</summary>
internal static class BuildSummary
{
    private static readonly System.Text.RegularExpressions.Regex Diagnostic = new(
        @"^(?<file>.*?)\(\d+(?:,\d+)?\): (?<kind>error|warning) (?<code>[A-Z]+\d+):.*\[(?<project>[^\]]+)\]\s*$",
        System.Text.RegularExpressions.RegexOptions.Multiline);

    public static string Of(string output)
    {
        // MSBuild repeats each diagnostic (inline, then in the summary), so count each file, line, code and project once.
        var groups = Diagnostic.Matches(output)
            .Select(m => (Project: m.Groups["project"].Value, Kind: m.Groups["kind"].Value, Key: m.Value))
            .DistinctBy(d => d.Key)
            .Select(d => (d.Project, d.Kind))
            .GroupBy(d => d.Project)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => "  " + Strings.Format("BuildCountLine", Path.GetFileName(g.Key), g.Count(d => d.Kind == "error"), g.Count(d => d.Kind == "warning")))
            .ToList();
        if (groups.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(Environment.NewLine, [Strings.Get("BuildDiagnosticsHeader"), .. groups]) + Environment.NewLine;
    }
}
