using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class CoordinatorAdminTests
{
    private static (FixtureSolution Fixture, string Sln) Setup()
    {
        var fixture = new FixtureSolution();
        fixture.WriteProject("src/App/App.csproj");
        fixture.Write("src/App/A.cs", "namespace N { public class A { } }");
        fixture.Write("src/App/B.cs", "namespace N { public class B { } }");
        return (fixture, fixture.WriteSln("App.sln", "src/App/App.csproj"));
    }

    private static IndexCoordinator Coordinator(FixtureSolution fixture) =>
        new([fixture.Root], Path.Combine(fixture.Root, "idx"), TimeSpan.FromMilliseconds(10));

    [Fact]
    public async Task ReindexParsesEveryFileAgainEvenWhenNothingChanged()
    {
        var (fixture, sln) = Setup();
        using var _ = fixture;
        using var coordinator = Coordinator(fixture);
        await coordinator.ReconcileAllAsync();

        var run = await coordinator.ReindexAsync(sln);

        Assert.NotNull(run);
        Assert.Equal(2, run!.FilesParsed);
    }

    [Fact]
    public async Task ReindexOfAnUnknownSolutionDoesNothing()
    {
        var (fixture, _) = Setup();
        using var _f = fixture;
        using var coordinator = Coordinator(fixture);
        await coordinator.ReconcileAllAsync();

        Assert.Null(await coordinator.ReindexAsync(Path.Combine(fixture.Root, "Missing.sln")));
    }

    [Fact]
    public async Task RootsAndQueueAreReported()
    {
        var (fixture, sln) = Setup();
        using var _ = fixture;
        using var coordinator = Coordinator(fixture);
        await coordinator.ReconcileAllAsync();

        Assert.Equal(Path.GetFullPath(fixture.Root), Assert.Single(coordinator.Roots), ignoreCase: true);
        Assert.Equal(0, coordinator.PendingCount);

        coordinator.Pause();
        coordinator.NotifyChanged(Path.Combine(fixture.Root, "src", "App", "A.cs"));

        Assert.Equal(1, coordinator.PendingCount);
        Assert.True(coordinator.IsPaused);
        Assert.Contains(coordinator.Solutions, s => string.Equals(s, sln, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CompletenessOfAnIndexedSolutionIsAnsweredWithoutTheDatabase()
    {
        var (fixture, sln) = Setup();
        using var _ = fixture;
        using var coordinator = Coordinator(fixture);
        await coordinator.ReconcileAllAsync();

        // The tray asks for every solution's counts while a pass is writing, so the answer must not open the database.
        // Emptying the table behind the coordinator's back shows where the answer comes from.
        var database = IndexLocator.DatabasePath(sln, Path.Combine(fixture.Root, "idx"), [fixture.Root]);
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={database};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM solution_files";
            command.ExecuteNonQuery();
        }

        Assert.Equal(2, coordinator.Completeness(sln).FilesTotal);
    }

    [Fact]
    public async Task TheCompletenessOfASolutionComesFromItsIndex()
    {
        var (fixture, sln) = Setup();
        using var _ = fixture;
        using var coordinator = Coordinator(fixture);
        await coordinator.ReconcileAllAsync();

        var completeness = coordinator.Completeness(sln);

        Assert.Equal(IndexLayer.L2, completeness.Layer);
        Assert.Equal(2, completeness.FilesTotal);
    }
}
