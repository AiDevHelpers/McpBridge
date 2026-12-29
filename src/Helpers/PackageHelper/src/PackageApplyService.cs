using System.Collections.Concurrent;
using System.Xml.Linq;

namespace AiDevHelpers.Helpers.PackageHelper;

/// <summary>One version change for one project (full path). <see cref="Projects"/> is every project that lists the package and takes it.</summary>
public sealed record PackageChange(string Project, string Package, string Current, string Version, string Note, IReadOnlyList<string>? Projects = null);

/// <summary>A package the plan leaves alone, and why.</summary>
public sealed record PackageSkip(string Project, string Package, string Current, string Note);

/// <summary>
/// What to move. <see cref="Packages"/> limits the plan to these ids. Nothing under <see cref="ExcludedFolders"/> (root-relative) is
/// planned. <see cref="Solution"/> is the file to list; with none, the first one in the folder.
/// </summary>
public sealed record PackagePlanOptions(
    IReadOnlyList<string>? Packages = null,
    bool NoNewMajor = false,
    IReadOnlyList<string>? ExcludedFolders = null,
    string? Solution = null);

public sealed record PackagePlan(string Token, string Root, IReadOnlyList<PackageChange> Changes, IReadOnlyList<PackageSkip> Skipped);

public sealed record PackageApplyResult(string Project, string Package, string Version, bool Ok, string? Error);

public sealed record PackageApplyOutcome(bool Ok, IReadOnlyList<PackageApplyResult> Results, string? Error);

/// <summary>Applies changes inside an IDE. A caller that has none runs <c>dotnet add package</c> instead.</summary>
public interface IPackageIde
{
    Task<IReadOnlyList<PackageApplyResult>> UpdateAsync(IReadOnlyList<PackageChange> changes, CancellationToken ct);
}

/// <summary>
/// Plans the NuGet updates of the solution at a folder and applies a plan once. Nothing is edited until <see cref="ConfirmAsync"/>
/// is called with the plan's token, and a plan whose projects changed since is refused.
/// </summary>
public sealed class PackageApplyService(IPackageRunner runner, IPackageSupport support)
{
    private sealed record Pending(PackagePlan Plan, PackagePlanOptions Options);

    private readonly ConcurrentDictionary<string, Pending> _pending = new();

    public async Task<PackagePlan> PlanAsync(string root, PackagePlanOptions options, CancellationToken ct = default)
    {
        var (changes, skipped) = await BuildAsync(root, options, ct);
        var plan = new PackagePlan(Guid.NewGuid().ToString("N"), root, changes, skipped);
        _pending[plan.Token] = new Pending(plan, options);
        return plan;
    }

    /// <summary>The root of a plan that has not been run yet, or null.</summary>
    public string? RootOf(string token) => _pending.TryGetValue(token, out var pending) ? pending.Plan.Root : null;

    public async Task<PackageApplyOutcome> ConfirmAsync(string token, IPackageIde? ide, CancellationToken ct = default)
    {
        if (!_pending.TryRemove(token, out var pending))
        {
            return Refused(Strings.Get("UnknownOrUsedToken"));
        }

        var plan = pending.Plan;
        var (now, _) = await BuildAsync(plan.Root, pending.Options, ct);
        var current = now.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (plan.Changes.Any(change => !current.Contains(Key(change))))
        {
            return Refused(Strings.Get("PackagePlanStale"));
        }

        var results = plan.Changes.Count == 0
            ? []
            : ide is null ? await AddAsync(plan, ct) : await ide.UpdateAsync(plan.Changes, ct);
        return new PackageApplyOutcome(results.All(r => r.Ok), results, null);
    }

    private static string Key(PackageChange change) => $"{change.Project}|{change.Package}|{change.Current}|{change.Version}";

    private static PackageApplyOutcome Refused(string error) => new(false, [], error);

    private async Task<IReadOnlyList<PackageApplyResult>> AddAsync(PackagePlan plan, CancellationToken ct)
    {
        var results = new List<PackageApplyResult>();
        foreach (var change in plan.Changes)
        {
            var (exit, output) = await runner.RunAsync(plan.Root, ["add", change.Project, "package", change.Package, "--version", change.Version], ct);
            results.Add(new PackageApplyResult(change.Project, change.Package, change.Version, exit == 0, exit == 0 ? null : output.Trim()));
        }

        return results;
    }

    private async Task<(IReadOnlyList<PackageChange> Changes, IReadOnlyList<PackageSkip> Skipped)> BuildAsync(string root, PackagePlanOptions options, CancellationToken ct)
    {
        var updates = await OutdatedAsync(root, options.Solution, ct);
        if (options.ExcludedFolders is { Count: > 0 } excluded)
        {
            var folders = excluded.Select(f => Path.GetFullPath(Path.Combine(root, f)) + Path.DirectorySeparatorChar).ToList();
            updates = updates.Where(u => !folders.Any(f => Path.GetFullPath(u.Project, root).StartsWith(f, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        if (options.Packages is { Count: > 0 } wanted)
        {
            updates = updates.Where(u => wanted.Contains(u.Package, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        var changes = new List<PackageChange>();
        var skipped = new List<PackageSkip>();
        var usable = new List<PackageUpdate>();

        // One entry per project and package: a multi-target project lists the same reference once per framework.
        foreach (var group in updates.GroupBy(u => (Project: u.Project.ToUpperInvariant(), Package: u.Package.ToUpperInvariant())))
        {
            var first = group.First();
            if (group.Select(u => u.Current).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            {
                skipped.Add(new PackageSkip(first.Project, first.Package, first.Current, Strings.Get("PackagePerFrameworkVersions")));
                continue;
            }

            var chosen = Lowest(group);
            if (IsImported(root, chosen.Project, chosen.Package))
            {
                // dotnet add package cannot change a reference that another file declares.
                skipped.Add(new PackageSkip(chosen.Project, chosen.Package, chosen.Current, Strings.Get("PackageImportedReference")));
            }
            else if (chosen.Chosen is null)
            {
                skipped.Add(new PackageSkip(chosen.Project, chosen.Package, chosen.Current, chosen.Note));
            }
            else if (options.NoNewMajor && PackageUpdateRule.Parse(chosen.Chosen)?.Major > PackageUpdateRule.Parse(chosen.Current)?.Major)
            {
                skipped.Add(new PackageSkip(chosen.Project, chosen.Package, chosen.Current, Strings.Format("PackageNewMajorSkipped", chosen.Chosen)));
            }
            else
            {
                usable.Add(chosen);
            }
        }

        // Projects under one Directory.Packages.props share the version, so they get one change: the lowest any of them allows.
        foreach (var group in usable.GroupBy(u => (Scope: (CentralPropsFor(u.Project) ?? u.Project).ToUpperInvariant(), Package: u.Package.ToUpperInvariant())))
        {
            var lowest = Lowest(group);
            var others = group.Select(u => u.Chosen!).Where(v => v != lowest.Chosen).Distinct().ToList();
            var note = others.Count == 0 ? lowest.Note : Strings.Format("PackageCentralConflict", string.Join(", ", others), lowest.Chosen);
            changes.Add(new PackageChange(lowest.Project, lowest.Package, lowest.Current, lowest.Chosen!, note, group.Select(u => u.Project).Distinct(StringComparer.OrdinalIgnoreCase).ToList()));
        }

        return (changes, skipped);
    }

    // The entry with the lowest chosen version; one with nothing allowed wins, so a shared version never outruns a project.
    private static PackageUpdate Lowest(IEnumerable<PackageUpdate> group) =>
        group.OrderBy(u => u.Chosen is null ? null : PackageUpdateRule.Parse(u.Chosen)).First();

    // Not central, not declared by the project itself, and declared by a .props or .targets file under the root.
    private static bool IsImported(string root, string project, string package)
    {
        var path = Path.GetFullPath(project, root);
        if (!File.Exists(path) || CentralPropsFor(path) is not null || Declares(path, package))
        {
            return false;
        }

        return PackageChecks.Enumerate(root, "*.props").Concat(PackageChecks.Enumerate(root, "*.targets")).Any(f => Declares(f, package));
    }

    private static bool Declares(string file, string package) => XDocument.Load(file).Descendants()
        .Any(e => e.Name.LocalName == "PackageReference"
            && string.Equals((string?)e.Attribute("Include") ?? (string?)e.Attribute("Update"), package, StringComparison.OrdinalIgnoreCase));

    private async Task<IReadOnlyList<PackageUpdate>> OutdatedAsync(string root, string? named, CancellationToken ct)
    {
        var solution = named ?? Directory.EnumerateFiles(root, "*.slnx").Concat(Directory.EnumerateFiles(root, "*.sln")).FirstOrDefault()
            ?? throw new InvalidOperationException(Strings.Format("PackageNoSolution", root));
        var planner = new OutdatedPlanner(runner, support);
        try
        {
            return await planner.PlanAsync(root, Path.GetFileName(solution), ct);
        }
        catch (InvalidOperationException)
        {
            // dotnet list fails for the whole solution when one project is not a PackageReference project.
            var updates = new List<PackageUpdate>();
            var listed = false;
            foreach (var project in PackageChecks.Enumerate(root, "*.csproj"))
            {
                try
                {
                    updates.AddRange(await planner.PlanAsync(root, Path.GetRelativePath(root, project), ct));
                    listed = true;
                }
                catch (InvalidOperationException)
                {
                    // This project cannot be listed; the others still can.
                }
            }

            if (!listed)
            {
                throw;
            }

            return updates;
        }
    }

    private static string? CentralPropsFor(string project)
    {
        for (var folder = Path.GetDirectoryName(project); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            var props = Path.Combine(folder, "Directory.Packages.props");
            if (File.Exists(props))
            {
                var central = XDocument.Load(props).Descendants()
                    .Any(e => e.Name.LocalName == "ManagePackageVersionsCentrally" && e.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase));
                return central ? props : null;
            }
        }

        return null;
    }
}
