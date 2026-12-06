using AiDevHelpers.Data.Database;
using AiDevHelpers.Data.Database.Sqlite;
using AiDevHelpers.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AiDevHelpers.Data.Core.Tests;

public sealed class SemanticIndexServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "semantic-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;
    private readonly HashingEmbedder _embedder = new();
    private readonly SemanticIndexService _service;

    public SemanticIndexServiceTests()
    {
        _root = Path.Combine(_dir, "repo");
        _ = Directory.CreateDirectory(_root);
        string dbPath = Path.Combine(_dir, "index.db");
        IDbContextFactory<AiDevDbContext> factory = SqliteContextFactory.Factory(dbPath);
        new DatabaseInitializer(factory, new DatabaseLocation(dbPath), NullLogger<DatabaseInitializer>.Instance).InitializeAsync().GetAwaiter().GetResult();
        IUnitOfWork uow = new UnitOfWork(factory, new WriteGate(TimeSpan.FromSeconds(5)), NullLogger<UnitOfWork>.Instance);
        _service = new SemanticIndexService(uow, _embedder);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Test cleanup only.
        }
    }

    private static SourceFile File(string path, string text) => new(path, text);

    [Fact]
    public async Task Search_ranks_the_file_that_holds_the_term_first()
    {
        await _service.IndexAsync(_root,
        [
            File("Auth.cs", "class Auth { string Token() => zanzibar; }"),
            File("Billing.cs", "class Invoice { decimal Total() => 0; }"),
        ]);

        IReadOnlyList<SemanticHit> hits = await _service.SearchAsync(_root, "zanzibar", topK: 2);

        Assert.Equal("Auth.cs", hits[0].RelativePath);
    }

    [Fact]
    public async Task Unchanged_files_are_not_embedded_again()
    {
        SourceFile[] files = [File("A.cs", "alpha beta"), File("B.cs", "gamma delta")];
        _ = await _service.IndexAsync(_root, files);
        int after = _embedder.InputsEmbedded;

        IndexRunStats stats = await _service.IndexAsync(_root, files);

        Assert.Equal(after, _embedder.InputsEmbedded);
        Assert.Equal(0, stats.ChunksEmbedded);
    }

    [Fact]
    public async Task A_changed_file_is_embedded_and_a_removed_file_leaves_the_index()
    {
        _ = await _service.IndexAsync(_root, [File("A.cs", "alpha"), File("B.cs", "omega")]);

        IndexRunStats stats = await _service.IndexAsync(_root, [File("A.cs", "alpha changed")]);

        Assert.Equal(1, stats.ChunksEmbedded);
        IReadOnlyList<SemanticHit> hits = await _service.SearchAsync(_root, "omega", topK: 5);
        Assert.DoesNotContain(hits, h => h.RelativePath == "B.cs");
    }

    [Fact]
    public void Vectors_round_trip_through_the_blob_form()
    {
        float[] v = [0.5f, -1.25f, 3f];

        float[] back = VectorCodec.FromBytes(VectorCodec.ToBytes(v));

        Assert.Equal(v, back);
    }
}

