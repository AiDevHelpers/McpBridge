using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class BufferIndexTests
{
    private const string Saved = "namespace N { public class SavedThing { public void Run() { } } }";
    private const string Edited = "namespace N { public class EditedThing { public void Run() { } } }";

    private static (FixtureSolution Fixture, string Sln, string File) Setup()
    {
        var fixture = new FixtureSolution();
        fixture.WriteProject("src/App/App.csproj");
        var file = fixture.Write("src/App/Thing.cs", Saved);
        var sln = fixture.WriteSln("App.sln", "src/App/App.csproj");
        return (fixture, sln, file);
    }

    [Fact]
    public void AnUnsavedBufferIsQueryableBeforeTheFileIsSaved()
    {
        var (fixture, sln, file) = Setup();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        Assert.True(index.IndexBuffer(sln, file, Edited));

        Assert.Contains(index.Query(sln, "EditedThing", 5).Hits, h => h.Name == "EditedThing");
        Assert.DoesNotContain(index.Query(sln, "SavedThing", 5).Hits, h => h.Name == "SavedThing");
    }

    [Fact]
    public void TheNextDiskRunReplacesTheBufferWithTheFile()
    {
        var (fixture, sln, file) = Setup();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);
        index.IndexBuffer(sln, file, Edited);

        index.IndexSolution(sln);

        Assert.Contains(index.Query(sln, "SavedThing", 5).Hits, h => h.Name == "SavedThing");
        Assert.DoesNotContain(index.Query(sln, "EditedThing", 5).Hits, h => h.Name == "EditedThing");
    }

    [Fact]
    public void ASavedBufferThatMatchesTheFileSurvivesTheNextDiskRun()
    {
        var (fixture, sln, file) = Setup();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);
        File.WriteAllText(file, Edited);
        index.IndexBuffer(sln, file, Edited);

        var run = index.IndexSolution(sln);

        Assert.Equal(0, run.FilesParsed);
        Assert.Contains(index.Query(sln, "EditedThing", 5).Hits, h => h.Name == "EditedThing");
    }

    [Fact]
    public void SyncingBuffersIndexesDirtyOnesAndReleasesOnesThatAreNoLongerDirty()
    {
        var (fixture, sln, file) = Setup();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        Assert.Equal(1, index.SyncBuffers(sln, [(file, Edited)]));
        Assert.Contains(index.Query(sln, "EditedThing", 5).Hits, h => h.Name == "EditedThing");

        Assert.Equal(0, index.SyncBuffers(sln, []));
        Assert.Contains(index.Query(sln, "SavedThing", 5).Hits, h => h.Name == "SavedThing");
        Assert.DoesNotContain(index.Query(sln, "EditedThing", 5).Hits, h => h.Name == "EditedThing");
    }

    [Fact]
    public void AFileOutsideTheSolutionIsRefused()
    {
        var (fixture, sln, _) = Setup();
        using var _f = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        Assert.False(index.IndexBuffer(sln, Path.Combine(fixture.Root, "other", "Nope.cs"), Edited));
    }

    [Fact]
    public void SecretsInABufferAreScannedLikeAnyOtherSource()
    {
        var (fixture, sln, file) = Setup();
        using var _ = fixture;
        var key = Seeds.Microsoft[0];
        using (var index = CodeIndex.Open(fixture.DbPath))
        {
            index.IndexSolution(sln);
            index.IndexBuffer(sln, file, "namespace N { public class Leaky { public string Note = \"" + key + "\"; } }");

            Assert.NotEmpty(index.GetFindings(sln));
            Assert.DoesNotContain(index.Query(sln, "Leaky", 10).Hits, h => h.Name.Contains(key, StringComparison.Ordinal));
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.DoesNotContain(key, System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(fixture.DbPath)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCoordinatorKeepsABufferThroughAFlushOfOtherFiles()
    {
        var (fixture, sln, file) = Setup();
        using var _ = fixture;
        var other = fixture.Write("src/App/Other.cs", "namespace N { public class OtherOne { } }");
        using var coordinator = new IndexCoordinator([fixture.Root], Path.Combine(fixture.Root, "idx"), TimeSpan.FromMilliseconds(10));
        await coordinator.ReconcileAllAsync();

        Assert.True(coordinator.PushBuffer(sln, file, Edited));
        File.WriteAllText(other, "namespace N { public class OtherTwo { } }");
        coordinator.NotifyChanged(other);
        await coordinator.FlushAsync();

        Assert.Contains(coordinator.Query(sln, "EditedThing", 5).Hits, h => h.Name == "EditedThing");
        Assert.Contains(coordinator.Query(sln, "OtherTwo", 5).Hits, h => h.Name == "OtherTwo");
    }

    [Fact]
    public async Task ClosingABufferLetsTheFileOnDiskWin()
    {
        var (fixture, sln, file) = Setup();
        using var _ = fixture;
        using var coordinator = new IndexCoordinator([fixture.Root], Path.Combine(fixture.Root, "idx"), TimeSpan.FromMilliseconds(10));
        await coordinator.ReconcileAllAsync();
        coordinator.PushBuffer(sln, file, Edited);

        coordinator.DropBuffer(sln, file);
        coordinator.NotifyChanged(file);
        await coordinator.FlushAsync();

        Assert.Contains(coordinator.Query(sln, "SavedThing", 5).Hits, h => h.Name == "SavedThing");
    }
}
