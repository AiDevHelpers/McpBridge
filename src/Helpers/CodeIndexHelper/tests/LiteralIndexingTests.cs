using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class LiteralIndexingTests
{
    private static (FixtureSolution Fixture, string Sln) Build(Action<FixtureSolution>? more = null)
    {
        var fixture = new FixtureSolution();
        fixture.WriteProject("src/App/App.csproj");
        fixture.Write("src/App/Ring.cs", """
            namespace Fixture;

            /// <summary>Validates ring tokens for the camera feed. Second sentence is dropped.</summary>
            public class RingGate
            {
                public string Fail() => "Ring authentication failed for this camera.";
            }
            """);
        fixture.Write("src/App/appsettings.json", """{ "Auth": { "Ring": { "Mode": "strict" } } }""");
        more?.Invoke(fixture);
        return (fixture, fixture.WriteSln("App.sln", "src/App/App.csproj"));
    }

    [Fact]
    public void StringLiteralIsIndexedAsALiteralHit()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var hit = Assert.Single(index.Query(sln, "authentication failed", 10).Hits, h => h.Kind == "literal");

        Assert.StartsWith("Ring authentication failed", hit.Name);
        Assert.EndsWith("Ring.cs", hit.FilePath);
    }

    [Fact]
    public void DocCommentFirstSentenceIsTheSummary()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var hits = index.Query(sln, "camera feed", 10).Hits;

        var gate = hits.Single(h => h.Name == "RingGate");
        Assert.Equal("Validates ring tokens for the camera feed.", gate.Summary);
        Assert.Empty(index.Query(sln, "dropped", 10).Hits);
    }

    [Fact]
    public void NameMatchRanksAboveSummaryAndLiteralMatches()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var hits = index.Query(sln, "ring", 10).Hits;

        Assert.Equal("RingGate", hits[0].Name);
    }

    [Fact]
    public void AppSettingsValuesAreIndexedAsConfigHits()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var hit = Assert.Single(index.Query(sln, "strict", 10).Hits, h => h.Kind == "config");

        Assert.Equal("Auth:Ring:Mode", hit.Name);
    }

    [Fact]
    public void EnvironmentSpecificAndSecretFilesAreNeverRead()
    {
        var (fixture, sln) = Build(f =>
        {
            f.Write("src/App/appsettings.Production.json", """{ "Auth": { "Note": "zebraproduction" } }""");
            f.Write("src/App/secrets.json", """{ "Note": "zebrasecretsfile" }""");
            f.Write("src/App/.env", "Note=zebraenvfile");
            f.Write("src/App/cert.pem", "zebrapemfile");
            f.Write("src/App/Zebra.pfx", "zebrapfxfile");
        });
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        Assert.Empty(index.Query(sln, "zebraproduction zebrasecretsfile zebraenvfile zebrapemfile zebrapfxfile", 10).Hits);
        Assert.True(IndexFilter.IsExcluded("x/appsettings.Production.json"));
        Assert.True(IndexFilter.IsExcluded("x/.env"));
        Assert.True(IndexFilter.IsExcluded("x/secrets.json"));
        Assert.True(IndexFilter.IsExcluded("x/a.pfx"));
        Assert.True(IndexFilter.IsExcluded("x/a.pem"));
        Assert.False(IndexFilter.IsExcluded("x/appsettings.json"));
    }

    [Fact]
    public async Task GitIgnoredAnswersForMoreFilesThanThePipesHold()
    {
        using var repo = new TempGitRepo();
        repo.Commit("init", (".gitignore", "*.g.cs\n"));
        var files = Enumerable.Range(0, 20_000).Select(i => Path.Combine(repo.RepoPath, "src", $"Generated{i}.g.cs")).ToList();

        // git writes each ignored path back while it is still reading, so both pipes fill when only one side is served.
        var ignored = await Task.Run(() => IndexFilter.GitIgnored(files, repo.RepoPath)).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(files.Count, ignored.Count);
    }

    [Fact]
    public void GitIgnoredFilesAreNotIndexed()
    {
        using var repo = new TempGitRepo();
        repo.Commit("init", ("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"), (".gitignore", "Generated.cs\n"));
        File.WriteAllText(Path.Combine(repo.RepoPath, "src", "App", "Kept.cs"), "namespace N { public class KeptThing { } }");
        File.WriteAllText(Path.Combine(repo.RepoPath, "src", "App", "Generated.cs"), "namespace N { public class IgnoredThing { } }");
        var sln = Path.Combine(repo.RepoPath, "App.sln");
        File.WriteAllText(sln, "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"src\\App\\App.csproj\", \"{" + Guid.NewGuid() + "}\"\nEndProject\n");
        var db = Path.Combine(Path.GetTempPath(), "ctx-ign-" + Guid.NewGuid().ToString("N") + ".db");
        using var index = CodeIndex.Open(db);
        try
        {
            index.IndexSolution(sln);

            Assert.Equal("KeptThing", index.Query(sln, "thing", 10).Hits.Single().Name);
        }
        finally
        {
            index.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(db) + "*").Concat([db]).Where(File.Exists))
                File.Delete(f);
        }
    }
}
