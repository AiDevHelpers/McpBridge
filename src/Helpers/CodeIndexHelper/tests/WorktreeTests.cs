using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class WorktreeTests : IDisposable
{
    private const string Auth = """
        namespace N;
        public class AuthThing
        {
            public int Count { get; set; }
            public bool Validate(string a) => a.Length > 0;
        }
        """;

    private const string Other = """
        namespace N;
        public class OtherThing
        {
            public void Keep() { }
            public void Gone() { }
        }
        """;

    private readonly TempGitRepo _repo = new();
    private readonly string _worktree = Path.Combine(Path.GetTempPath(), "ctx-wt-" + Guid.NewGuid().ToString("N"));
    private readonly string _dbDir = Path.Combine(Path.GetTempPath(), "ctx-wtdb-" + Guid.NewGuid().ToString("N"));

    public WorktreeTests()
    {
        var slnText = "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"App\\App.csproj\", \"{" + Guid.NewGuid() + "}\"\nEndProject\n";
        _repo.Commit("base", ("src/App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"), ("src/App/Auth.cs", Auth), ("src/App/Other.cs", Other), ("src/App.sln", slnText));
        _repo.Run("branch", "-M", "base");
        _repo.Run("worktree", "add", "-q", _worktree, "-b", "feature");
    }

    private string MainSln => Path.Combine(_repo.RepoPath, "src", "App.sln");

    private string WorktreeSln => Path.Combine(_worktree, "src", "App.sln");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var dir in new[] { _worktree, _dbDir }.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);

            Directory.Delete(dir, true);
        }

        _repo.Dispose();
    }

    [Fact]
    public void WorktreesAreListedWithTheMainOneFirst()
    {
        var list = GitRepo.Worktrees(_repo.RepoPath);

        Assert.Equal(2, list.Count);
        Assert.True(list[0].IsMain);
        Assert.Equal("base", list[0].Branch);
        Assert.Equal("feature", list[1].Branch);
        Assert.Equal(Path.GetFullPath(_worktree), list[1].Path, ignoreCase: true);
        Assert.Equal(Path.GetFullPath(_repo.RepoPath), GitRepo.MainWorktree(_worktree), ignoreCase: true);
    }

    [Fact]
    public void NewWorktreeReusesBaseRecordsAndParsesOnlyChangedFiles()
    {
        using var index = CodeIndex.Open(Path.Combine(_dbDir, "x.db"));
        index.IndexSolution(MainSln);

        var first = index.IndexSolution(WorktreeSln);
        File.WriteAllText(Path.Combine(_worktree, "src", "App", "Auth.cs"), Auth.Replace("AuthThing", "AuthChanged"));
        var second = index.IndexSolution(WorktreeSln);

        Assert.Equal(0, first.FilesParsed);
        Assert.Equal(2, first.FilesReused);
        Assert.Equal(1, second.FilesParsed);
        Assert.Equal("OtherThing", index.Query(WorktreeSln, "other thing", 5).Hits.First(h => h.Kind == "class").Name);
        // Raw lookup: the scanned Query would redact the GUID-like temp folder name in the path.
        Assert.StartsWith(Path.GetFullPath(_worktree), index.QueryRaw(WorktreeSln, "other thing", 5).Hits.First(h => h.Kind == "class").FilePath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("AuthThing", index.Query(MainSln, "auth thing", 5).Hits.First(h => h.Kind == "class").Name);
    }

    [Fact]
    public void ChangedSetCoversCommittedWorkingAndNewFiles()
    {
        File.WriteAllText(Path.Combine(_worktree, "src", "App", "Auth.cs"), Auth.Replace("Validate", "Check"));
        _repo.Run("-C", _worktree, "commit", "-aqm", "change auth");
        File.WriteAllText(Path.Combine(_worktree, "src", "App", "Other.cs"), Other + "\n// edit\n");
        File.WriteAllText(Path.Combine(_worktree, "src", "App", "New.cs"), "namespace N; public class NewThing { }");

        var set = ChangeSetBuilder.Build(_worktree, "base");

        Assert.Equal("base", set.BaseRef);
        Assert.NotNull(set.MergeBase);
        var byName = set.Files.ToDictionary(f => Path.GetFileName(f.FullPath), f => f.Status);
        Assert.Equal("M", byName["Auth.cs"]);
        Assert.Equal("M", byName["Other.cs"]);
        Assert.Equal("A", byName["New.cs"]);
        Assert.DoesNotContain("App.csproj", byName.Keys);
    }

    [Fact]
    public void SymbolDiffListsAddedRemovedAndModifiedSymbols()
    {
        File.WriteAllText(
            Path.Combine(_worktree, "src", "App", "Auth.cs"),
            Auth.Replace("public int Count", "public long Count").Replace("public bool Validate(string a)", "public bool Validate(string a, int b)") + "\n");
        File.WriteAllText(Path.Combine(_worktree, "src", "App", "Other.cs"), Other.Replace("    public void Gone() { }\n", string.Empty));
        File.WriteAllText(Path.Combine(_worktree, "src", "App", "New.cs"), "namespace N; public class NewThing { }");

        var changes = SymbolDiff.Compute(ChangeSetBuilder.Build(_worktree, "base"));

        var pairs = changes.Select(c => (c.Kind, c.Name)).ToHashSet();
        Assert.Contains((SymbolChangeKind.Modified, "Count"), pairs);
        Assert.Contains((SymbolChangeKind.Added, "NewThing"), pairs);
        Assert.Contains((SymbolChangeKind.Removed, "Gone"), pairs);
        Assert.Contains((SymbolChangeKind.Added, "Validate"), pairs);
        Assert.Contains((SymbolChangeKind.Removed, "Validate"), pairs);
        Assert.DoesNotContain(pairs, p => p.Name is "Keep" or "AuthThing" or "OtherThing");
    }

    [Fact]
    public void UnknownBaseRefGivesNoChangeSet()
    {
        Assert.Null(BaseRefResolver.Resolve(_worktree, "no-such-ref"));
        Assert.Equal("base", BaseRefResolver.Resolve(_worktree, "base"));
        Assert.Empty(ChangeSetBuilder.Build(_worktree, "no-such-ref").Files);
    }

    [Fact]
    public void ChangedSymbolsRankAboveEquallyRelevantUnchangedOnes()
    {
        using var fixture = new FixtureSolution();
        fixture.WriteProject("a/A.csproj");
        fixture.Write("a/Foo.cs", "namespace N { public class RingFoo { } }");
        fixture.Write("a/Bar.cs", "namespace N { public class RingBar { } }");
        var sln = fixture.WriteSln("A.sln", "a/A.csproj");
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);
        var changes = new ChangeContext("base", new HashSet<string>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, SymbolChangeKind> { ["T:N.RingFoo"] = SymbolChangeKind.Added });

        var plain = CodeContextBuilder.Build(index, sln, "ring", 2000);
        var boosted = CodeContextBuilder.Build(index, sln, "ring", 2000, changes);

        Assert.Equal("RingBar", plain.Entries[0].Name); // equal relevance: name order
        Assert.Equal("RingFoo", boosted.Entries[0].Name);
        Assert.Contains(boosted.Entries[0].Why, w => w.Contains("changed", StringComparison.OrdinalIgnoreCase) && w.Contains("base"));
        Assert.DoesNotContain(plain.Entries.SelectMany(e => e.Why), w => w.Contains("changed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CoordinatorFollowsWorktreesOutsideItsRootsIntoTheSameDatabase()
    {
        using var coordinator = new IndexCoordinator([_repo.RepoPath], _dbDir, TimeSpan.FromMilliseconds(50));

        await coordinator.ReconcileAllAsync();

        Assert.Contains(coordinator.Solutions, s => s.Equals(Path.GetFullPath(WorktreeSln), StringComparison.OrdinalIgnoreCase));
        Assert.Equal(
            IndexLocator.DatabasePath(MainSln, _dbDir, [_repo.RepoPath]),
            IndexLocator.DatabasePath(WorktreeSln, _dbDir, [_repo.RepoPath]),
            ignoreCase: true);
        Assert.Equal("AuthThing", coordinator.Query(WorktreeSln, "auth thing", 5).Hits.First(h => h.Kind == "class").Name);
    }
}
