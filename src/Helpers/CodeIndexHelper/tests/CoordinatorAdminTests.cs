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
        var database = IndexLocator.DatabasePath(sln, Path.Combine(fixture.Root, "idx"));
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
    public async Task APassDeletesTheOldRootDatabaseAndThoseOfRemovedSolutions()
    {
        var (fixture, sln) = Setup();
        using var _ = fixture;
        var directory = Path.Combine(fixture.Root, "idx");
        var other = fixture.WriteSln("Other.sln", "src/App/App.csproj");
        var oldRootDatabase = IndexLocator.DatabasePathForFolder(fixture.Root, directory);
        using (CodeIndex.Open(oldRootDatabase))
        {
        }

        using var coordinator = Coordinator(fixture);
        await coordinator.ReconcileAllAsync();
        var removed = IndexLocator.DatabasePath(other, directory);
        Assert.True(File.Exists(removed));
        Assert.False(File.Exists(oldRootDatabase));

        File.Delete(other);
        await coordinator.ReconcileAllAsync();

        Assert.False(File.Exists(removed));
        Assert.True(File.Exists(IndexLocator.DatabasePath(sln, directory)));
    }

    [Fact]
    public void ADatabaseIsInitializedOncePerProcess()
    {
        var (fixture, _) = Setup();
        using var _f = fixture;
        var database = Path.Combine(fixture.Root, "idx", "once.db");
        using (CodeIndex.Open(database))
        {
        }

        static long Tables(string database, string sql)
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={database};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar() is long count ? count : 0;
        }

        // ANALYZE waits on a running pass, so only the first open of a file may run it.
        Tables(database, "DROP TABLE IF EXISTS sqlite_stat1");
        using (CodeIndex.Open(database))
        {
        }

        Assert.Equal(0, Tables(database, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'sqlite_stat1'"));
    }

    [Fact]
    public async Task EverySolutionIsListedWithItsTotalBeforeTheFirstOneFinishes()
    {
        var (fixture, _) = Setup();
        using var _f = fixture;
        fixture.WriteSln("Other.sln", "src/App/App.csproj");
        using var coordinator = Coordinator(fixture);
        IReadOnlyList<SolutionProgress>? atFirst = null;
        coordinator.Changed += e =>
        {
            if (e.Kind == IndexEventKind.SolutionIndexed)
                atFirst ??= coordinator.Progress;
        };

        await coordinator.ReconcileAllAsync();

        Assert.Equal(2, atFirst!.Count);
        Assert.All(atFirst, p => Assert.Equal(2, p.FilesTotal));
        Assert.Single(atFirst, p => p.State == SolutionState.Queued);
        Assert.All(coordinator.Progress, p => Assert.Equal((SolutionState.Done, 2), (p.State, p.FilesIndexed)));
    }

    [Fact]
    public async Task ASolutionThatCannotBeReadIsListedAsFailedAndTheRestAreIndexed()
    {
        var (fixture, _) = Setup();
        using var _f = fixture;
        fixture.Write("Bad.slnx", "<");
        using var coordinator = Coordinator(fixture);

        await coordinator.ReconcileAllAsync();

        var states = coordinator.Progress.ToDictionary(p => Path.GetFileName(p.Solution), p => p.State);
        Assert.Equal(SolutionState.Failed, states["Bad.slnx"]);
        Assert.Equal(SolutionState.Done, states["App.sln"]);
    }

    private sealed class Chats : IActiveFolders
    {
        public List<string> Now { get; } = [];

        public IReadOnlyCollection<string> Folders => Now.ToArray();

        public event Action? Changed;

        public void Tell() => Changed?.Invoke();
    }

    private static (FixtureSolution Fixture, string A, string B, string C) Three()
    {
        var fixture = new FixtureSolution();
        string Solution(string folder)
        {
            fixture.WriteProject(folder + "/App/App.csproj");
            fixture.Write(folder + "/App/A.cs", "namespace N { public class A { } }");
            return fixture.WriteSln(folder + "/App.sln", "App/App.csproj");
        }

        return (fixture, Solution("a"), Solution("b"), Solution("c"));
    }

    private static List<string> Indexed(IndexCoordinator coordinator)
    {
        var order = new List<string>();
        coordinator.Changed += e =>
        {
            if (e.Kind == IndexEventKind.SolutionIndexed)
                order.Add(Path.GetFileName(Path.GetDirectoryName(e.Solution)!));
        };
        return order;
    }

    [Fact]
    public async Task WhileAChatIsActiveOnlyItsFolderIsIndexedAndTheRestFollows()
    {
        var (fixture, a, _, _) = Three();
        using var _f = fixture;
        var chats = new Chats();
        chats.Now.Add(Path.GetDirectoryName(a)!);
        using var coordinator = new IndexCoordinator([fixture.Root], Path.Combine(fixture.Root, "idx"), TimeSpan.FromMilliseconds(10), active: chats);
        var order = Indexed(coordinator);

        await coordinator.ReconcileAllAsync();

        Assert.Equal(["a"], order);
        Assert.Equal(2, coordinator.Progress.Count(p => p.State == SolutionState.Waiting));

        chats.Now.Clear();
        await coordinator.DrainWaitingAsync();

        Assert.Equal(["a", "b", "c"], order);
        Assert.All(coordinator.Progress, p => Assert.Equal(SolutionState.Done, p.State));
    }

    [Fact]
    public async Task AChatThatArrivesDuringAPassGoesNext()
    {
        var (fixture, _, _, c) = Three();
        using var _f = fixture;
        var chats = new Chats();
        using var coordinator = new IndexCoordinator([fixture.Root], Path.Combine(fixture.Root, "idx"), TimeSpan.FromMilliseconds(10), active: chats);
        var order = Indexed(coordinator);
        coordinator.Changed += e =>
        {
            if (e.Kind == IndexEventKind.SolutionIndexed && chats.Now.Count == 0)
                chats.Now.Add(Path.GetDirectoryName(c)!);
        };

        await coordinator.ReconcileAllAsync();

        Assert.Equal(["a", "c"], order);
    }

    [Fact]
    public async Task AChatInAFolderWithNoSolutionHoldsNothingBack()
    {
        var (fixture, _, _, _) = Three();
        using var _f = fixture;
        var chats = new Chats();
        chats.Now.Add(Path.Combine(fixture.Root, "docs"));
        using var coordinator = new IndexCoordinator([fixture.Root], Path.Combine(fixture.Root, "idx"), TimeSpan.FromMilliseconds(10), active: chats);
        var order = Indexed(coordinator);

        await coordinator.ReconcileAllAsync();

        Assert.Equal(["a", "b", "c"], order);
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
