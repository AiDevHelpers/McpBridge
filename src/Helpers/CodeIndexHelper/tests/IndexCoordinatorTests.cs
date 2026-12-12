using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class IndexCoordinatorTests
{
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(50);

    private static (FixtureSolution Fixture, string Root, string Sln, IndexCoordinator Coordinator) Build()
    {
        var fixture = new FixtureSolution();
        fixture.WriteProject("src/App/App.csproj");
        fixture.Write("src/App/Alpha.cs", "namespace N { public class AlphaThing { } }");
        fixture.Write("src/App/Beta.cs", "namespace N { public class BetaThing { } }");
        var sln = fixture.WriteSln("src/App.sln", "App/App.csproj");
        var root = Path.Combine(fixture.Root, "src");
        var coordinator = new IndexCoordinator([root], Path.Combine(fixture.Root, "idx"), Fast);
        return (fixture, root, sln, coordinator);
    }

    private static string[] Names(IndexCoordinator coordinator, string sln, string text) =>
        coordinator.Query(sln, text, 10).Hits.Select(h => h.Name).ToArray();

    [Fact]
    public async Task ReconcileIndexesEverySolutionUnderTheRoots()
    {
        var (fixture, _, sln, coordinator) = Build();
        using var _ = fixture;
        using var __ = coordinator;

        await coordinator.ReconcileAllAsync();

        Assert.Equal(["AlphaThing", "BetaThing"], Names(coordinator, sln, "thing").Order().ToArray());
        Assert.Equal(IndexLayer.L2, coordinator.Query(sln, "thing", 10).Completeness.Layer);
    }

    [Fact]
    public async Task SecondRunIsCheapBecauseUnchangedFilesAreNotReadOrParsed()
    {
        var (fixture, _, sln, coordinator) = Build();
        using var _ = fixture;
        using var __ = coordinator;

        var first = await coordinator.ReconcileAllAsync();
        var second = await coordinator.ReconcileAllAsync();

        Assert.Equal(2, first.Single(r => r.Solution == sln).Result.FilesParsed);
        var warm = second.Single(r => r.Solution == sln).Result;
        Assert.Equal(0, warm.FilesParsed);
        Assert.Equal(0, warm.FilesHashed);
        Assert.Equal(2, warm.FilesSkipped);
    }

    [Fact]
    public async Task EditedFileIsReindexedAfterANotification()
    {
        var (fixture, _, sln, coordinator) = Build();
        using var _ = fixture;
        using var __ = coordinator;
        await coordinator.ReconcileAllAsync();

        var alpha = fixture.Write("src/App/Alpha.cs", "namespace N { public class AlphaRenamed { } }");
        coordinator.NotifyChanged(alpha);
        await coordinator.FlushAsync();

        Assert.Contains("AlphaRenamed", Names(coordinator, sln, "renamed"));
        Assert.DoesNotContain("AlphaThing", Names(coordinator, sln, "alpha thing"));
    }

    [Fact]
    public async Task RenamedFileMovesItsSymbols()
    {
        var (fixture, _, sln, coordinator) = Build();
        using var _ = fixture;
        using var __ = coordinator;
        await coordinator.ReconcileAllAsync();

        var oldPath = Path.Combine(fixture.Root, "src", "App", "Beta.cs");
        var newPath = Path.Combine(fixture.Root, "src", "App", "Gamma.cs");
        File.Move(oldPath, newPath);
        coordinator.NotifyChanged(oldPath);
        coordinator.NotifyChanged(newPath);
        await coordinator.FlushAsync();

        var hit = coordinator.Query(sln, "beta thing", 10).Hits.Single(h => h.Name == "BetaThing");
        Assert.EndsWith("Gamma.cs", hit.FilePath);
    }

    [Fact]
    public async Task NewSolutionFileIsFoundAfterANotification()
    {
        var (fixture, root, _, coordinator) = Build();
        using var _ = fixture;
        using var __ = coordinator;
        await coordinator.ReconcileAllAsync();

        fixture.WriteProject("src/Other/Other.csproj");
        fixture.Write("src/Other/Delta.cs", "namespace N { public class DeltaThing { } }");
        var other = fixture.WriteSln("src/Other.sln", "Other/Other.csproj");
        coordinator.NotifyChanged(other);
        await coordinator.FlushAsync();

        Assert.Equal("DeltaThing", Names(coordinator, other, "delta").Single());
        Assert.Contains(coordinator.Solutions, s => s.Equals(other, StringComparison.OrdinalIgnoreCase));
        Assert.StartsWith(root, other);
    }

    [Fact]
    public async Task MissedEventIsRecoveredByTheNextReconcile()
    {
        var (fixture, _, sln, coordinator) = Build();
        using var _ = fixture;
        using var __ = coordinator;
        await coordinator.ReconcileAllAsync();

        fixture.Write("src/App/Alpha.cs", "namespace N { public class AlphaMissed { } }");
        await coordinator.ReconcileAllAsync();

        Assert.Contains("AlphaMissed", Names(coordinator, sln, "missed"));
    }

    [Fact]
    public async Task BranchSwitchUpdatesTheIndexFromTheGitDiff()
    {
        using var repo = new TempGitRepo();
        var slnText = "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"App\\App.csproj\", \"{" + Guid.NewGuid() + "}\"\nEndProject\n";
        repo.Commit("one", ("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"), ("src/App/Thing.cs", "namespace N { public class OnMain { } }"), ("src/App.sln", slnText));
        var sln = Path.Combine(repo.RepoPath, "src", "App.sln");
        repo.Run("checkout", "-q", "-b", "feature");
        repo.Commit("two", ("src/App/Thing.cs", "namespace N { public class OnFeature { } }"));
        repo.Run("checkout", "-q", "-");
        using var coordinator = new IndexCoordinator([repo.RepoPath], Path.Combine(repo.RepoPath, ".idx"), Fast);
        await coordinator.ReconcileAllAsync();
        Assert.Contains("OnMain", Names(coordinator, sln, "on main"));

        repo.Run("checkout", "-q", "feature");
        coordinator.NotifyChanged(Path.Combine(repo.RepoPath, ".git", "HEAD"));
        await coordinator.FlushAsync();

        Assert.Contains("OnFeature", Names(coordinator, sln, "on feature"));
        Assert.DoesNotContain("OnMain", Names(coordinator, sln, "on main"));
    }

    [Fact]
    public async Task PausedCoordinatorQueuesChangesUntilResumed()
    {
        var (fixture, _, sln, coordinator) = Build();
        using var _ = fixture;
        using var __ = coordinator;
        await coordinator.ReconcileAllAsync();

        coordinator.Pause();
        var alpha = fixture.Write("src/App/Alpha.cs", "namespace N { public class AlphaPaused { } }");
        coordinator.NotifyChanged(alpha);
        await Task.Delay(300);
        Assert.Empty(Names(coordinator, sln, "paused"));
        Assert.Contains("AlphaThing", Names(coordinator, sln, "alpha thing"));

        coordinator.Resume();
        await coordinator.FlushAsync();

        Assert.Contains("AlphaPaused", Names(coordinator, sln, "paused"));
    }

    [Fact]
    public async Task RealFileWatcherPicksUpANewFile()
    {
        var (fixture, _, sln, coordinator) = Build();
        using var _ = fixture;
        using var __ = coordinator;
        await coordinator.ReconcileAllAsync();
        coordinator.Start();

        fixture.Write("src/App/Epsilon.cs", "namespace N { public class EpsilonThing { } }");

        var found = false;
        for (var i = 0; i < 100 && !found; i++)
        {
            await Task.Delay(100);
            found = Names(coordinator, sln, "epsilon").Contains("EpsilonThing");
        }

        Assert.True(found, "the watcher did not index the new file within 10 seconds");
    }

    [Fact]
    public async Task EventsReportEachSolutionIndexed()
    {
        var (fixture, _, sln, coordinator) = Build();
        using var _ = fixture;
        using var __ = coordinator;
        var events = new List<IndexEvent>();
        coordinator.Changed += events.Add;

        await coordinator.ReconcileAllAsync();

        Assert.Contains(events, e => e.Kind == IndexEventKind.SolutionIndexed && e.Solution == sln);
    }
}
