using System.Text.Json;
using Xunit;

namespace AiDevHelpers.Helpers.PackageHelper.Tests;

public sealed class PackageApplyServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("apply").FullName;

    public PackageApplyServiceTests() => File.WriteAllText(Path.Combine(_root, "App.slnx"), "<Solution />");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed record Ref(string Project, string Framework, string Id, string Current, string Latest);

    private sealed class FakeRunner : IPackageRunner
    {
        public List<Ref> References { get; set; } = [];
        public List<string> Adds { get; } = [];
        public string? FailingPackage { get; set; }
        public bool SolutionListFails { get; set; }
        public string? Listed { get; private set; }

        public Task<(int ExitCode, string Output)> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            if (arguments[0] == "add")
            {
                Adds.Add(string.Join(' ', arguments));
                return Task.FromResult(arguments[3] == FailingPackage ? (1, "add failed") : (0, string.Empty));
            }

            if (arguments[0] == "package")
            {
                return Task.FromResult((0, "{\"searchResult\":[{\"packages\":[{\"version\":\"8.0.5\"},{\"version\":\"10.0.1\"}]}]}"));
            }

            var target = arguments[1];
            Listed = target;
            if (SolutionListFails && target.EndsWith(".slnx", StringComparison.Ordinal))
            {
                return Task.FromResult((1, "not a PackageReference project"));
            }

            var projects = References
                .Where(r => target.EndsWith(".slnx", StringComparison.Ordinal) || r.Project.EndsWith(target, StringComparison.OrdinalIgnoreCase))
                .GroupBy(r => r.Project)
                .Select(p => new
                {
                    path = p.Key,
                    frameworks = p.GroupBy(r => r.Framework).Select(f => new
                    {
                        framework = f.Key,
                        topLevelPackages = f.Select(r => new { id = r.Id, resolvedVersion = r.Current, latestVersion = r.Latest }),
                    }),
                });
            return Task.FromResult((0, JsonSerializer.Serialize(new { projects }, new JsonSerializerOptions { WriteIndented = true })));
        }
    }

    private sealed class FakeIde : IPackageIde
    {
        public List<IReadOnlyList<PackageChange>> Calls { get; } = [];

        public Task<IReadOnlyList<PackageApplyResult>> UpdateAsync(IReadOnlyList<PackageChange> changes, CancellationToken ct)
        {
            Calls.Add(changes);
            return Task.FromResult<IReadOnlyList<PackageApplyResult>>(
                changes.Select((c, i) => new PackageApplyResult(c.Project, c.Package, c.Version, i == 0, i == 0 ? null : "boom")).ToList());
        }
    }

    private sealed class NoSupport : IPackageSupport
    {
        public Task<IReadOnlyList<string>> FrameworksAsync(string id, string version, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>(["netstandard2.0"]);
    }

    private readonly FakeRunner _runner = new();

    private PackageApplyService Service() => new(_runner, new NoSupport());

    private string Project(string name, bool central = false)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, central ? "central" : "plain", name)).FullName;
        if (central)
        {
            File.WriteAllText(Path.Combine(_root, "central", "Directory.Packages.props"),
                "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>");
        }

        var path = Path.Combine(folder, name + ".csproj");
        File.WriteAllText(path, "<Project />");
        return path;
    }

    [Fact]
    public async Task A_plan_has_one_change_per_project_and_package_and_edits_nothing()
    {
        var a = Project("A");
        _runner.References = [new(a, "net48", "Lib", "1.0.0", "2.0.0"), new(a, "net10.0", "Lib", "1.0.0", "2.0.0")];
        var plan = await Service().PlanAsync(_root, new PackagePlanOptions());
        Assert.Equal("2.0.0", Assert.Single(plan.Changes).Version);
        Assert.NotEmpty(plan.Token);
        Assert.Empty(_runner.Adds);
    }

    [Fact]
    public async Task Different_versions_per_framework_are_skipped()
    {
        var a = Project("A");
        _runner.References = [new(a, "net48", "Lib", "1.0.0", "3.0.0"), new(a, "net10.0", "Lib", "2.0.0", "3.0.0")];
        var plan = await Service().PlanAsync(_root, new PackagePlanOptions());
        Assert.Empty(plan.Changes);
        Assert.Contains("framework", Assert.Single(plan.Skipped).Note);
    }

    [Fact]
    public async Task A_central_version_takes_the_lowest_allowed_across_its_projects()
    {
        var a = Project("A", central: true);
        var b = Project("B", central: true);
        _runner.References = [new(a, "net8.0", "Microsoft.Extensions.Logging", "8.0.0", "10.0.1"), new(b, "net10.0", "Microsoft.Extensions.Logging", "8.0.0", "10.0.1")];
        var plan = await Service().PlanAsync(_root, new PackagePlanOptions());
        var change = Assert.Single(plan.Changes);
        Assert.Equal("8.0.5", change.Version);
        Assert.Contains("10.0.1", change.Note);
    }

    [Fact]
    public async Task The_filter_and_the_no_new_major_option_skip_with_a_reason()
    {
        var a = Project("A");
        _runner.References = [new(a, "net10.0", "Lib", "1.0.0", "2.0.0"), new(a, "net10.0", "Other", "1.0.0", "1.5.0"), new(a, "net10.0", "Third", "1.0.0", "1.5.0")];
        var plan = await Service().PlanAsync(_root, new PackagePlanOptions(["Lib", "Other"], NoNewMajor: true));
        Assert.Equal("Other", Assert.Single(plan.Changes).Package);
        Assert.Equal("Lib", Assert.Single(plan.Skipped).Package);
    }

    [Fact]
    public async Task An_unknown_or_reused_token_runs_nothing()
    {
        var a = Project("A");
        _runner.References = [new(a, "net10.0", "Lib", "1.0.0", "2.0.0")];
        var service = Service();
        Assert.False((await service.ConfirmAsync("nope", null)).Ok);
        var plan = await service.PlanAsync(_root, new PackagePlanOptions());
        Assert.True((await service.ConfirmAsync(plan.Token, null)).Ok);
        Assert.False((await service.ConfirmAsync(plan.Token, null)).Ok);
        Assert.Single(_runner.Adds);
    }

    [Fact]
    public async Task A_stale_plan_is_refused()
    {
        var a = Project("A");
        _runner.References = [new(a, "net10.0", "Lib", "1.0.0", "2.0.0")];
        var service = Service();
        var plan = await service.PlanAsync(_root, new PackagePlanOptions());
        _runner.References = [new(a, "net10.0", "Lib", "1.1.0", "2.0.0")];
        var result = await service.ConfirmAsync(plan.Token, null);
        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
        Assert.Empty(_runner.Adds);
    }

    [Fact]
    public async Task The_standalone_path_runs_dotnet_add_and_keeps_going_after_a_failure()
    {
        var a = Project("A");
        _runner.References = [new(a, "net10.0", "Bad", "1.0.0", "2.0.0"), new(a, "net10.0", "Good", "1.0.0", "2.0.0")];
        _runner.FailingPackage = "Bad";
        var service = Service();
        var result = await service.ConfirmAsync((await service.PlanAsync(_root, new PackagePlanOptions())).Token, null);
        Assert.False(result.Ok);
        Assert.Equal([false, true], result.Results.Select(r => r.Ok));
        Assert.Equal($"add {a} package Good --version 2.0.0", _runner.Adds[1]);
    }

    [Fact]
    public async Task The_ide_path_gets_every_change_in_one_call_and_reports_each()
    {
        var a = Project("A");
        _runner.References = [new(a, "net10.0", "One", "1.0.0", "2.0.0"), new(a, "net10.0", "Two", "1.0.0", "2.0.0")];
        var ide = new FakeIde();
        var service = Service();
        var result = await service.ConfirmAsync((await service.PlanAsync(_root, new PackagePlanOptions())).Token, ide);
        Assert.Equal(2, Assert.Single(ide.Calls).Count);
        Assert.False(result.Ok);
        Assert.Equal([true, false], result.Results.Select(r => r.Ok));
        Assert.Empty(_runner.Adds);
    }

    [Fact]
    public async Task Projects_under_an_excluded_folder_are_left_out()
    {
        var a = Project("A");
        var b = Project("B");
        _runner.References = [new(a, "net10.0", "Lib", "1.0.0", "2.0.0"), new(b, "net10.0", "Lib", "1.0.0", "2.0.0")];
        var plan = await Service().PlanAsync(_root, new PackagePlanOptions(ExcludedFolders: ["plain/B"]));
        Assert.Equal(a, Assert.Single(plan.Changes).Project);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public async Task A_central_change_names_every_project_that_lists_the_package()
    {
        var a = Project("A", central: true);
        var b = Project("B", central: true);
        _runner.References = [new(a, "net10.0", "Lib", "1.0.0", "2.0.0"), new(b, "net10.0", "Lib", "1.0.0", "2.0.0")];
        var plan = await Service().PlanAsync(_root, new PackagePlanOptions());
        Assert.Equal([a, b], Assert.Single(plan.Changes).Projects);
    }

    [Fact]
    public async Task A_reference_from_an_imported_props_file_is_skipped()
    {
        var a = Project("A");
        File.WriteAllText(Path.Combine(_root, "Directory.Build.props"), "<Project><ItemGroup><PackageReference Include=\"Lib\" Version=\"1.0.0\" /></ItemGroup></Project>");
        _runner.References = [new(a, "net10.0", "Lib", "1.0.0", "2.0.0")];
        var plan = await Service().PlanAsync(_root, new PackagePlanOptions());
        Assert.Empty(plan.Changes);
        Assert.Contains("imported", Assert.Single(plan.Skipped).Note);
    }

    [Fact]
    public async Task The_named_solution_is_the_one_listed()
    {
        File.WriteAllText(Path.Combine(_root, "Other.sln"), string.Empty);
        var a = Project("A");
        _runner.References = [new(a, "net10.0", "Lib", "1.0.0", "2.0.0")];
        await Service().PlanAsync(_root, new PackagePlanOptions(Solution: "Other.sln"));
        Assert.Equal("Other.sln", _runner.Listed);
    }

    [Fact]
    public async Task A_project_that_breaks_the_solution_listing_is_checked_per_project()
    {
        var a = Project("A");
        _runner.References = [new(a, "net10.0", "Lib", "1.0.0", "2.0.0")];
        _runner.SolutionListFails = true;
        Assert.Single((await Service().PlanAsync(_root, new PackagePlanOptions())).Changes);
    }
}
