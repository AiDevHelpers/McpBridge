using System.Text.Json;
using AiDevHelpers.Data.Common;
using AiDevHelpers.Data.Core;
using AiDevHelpers.Data.Database;
using AiDevHelpers.Data.Database.Sqlite;
using AiDevHelpers.MCP.Core.Semantic;
using AiDevHelpers.MCP.Core.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class SemanticIndexToolsTests : IDisposable
{
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "semantic-tools-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;
    private readonly SemanticIndexTools _tools;

    public SemanticIndexToolsTests()
    {
        _root = Path.Combine(_dir, "repo");
        _ = Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "Widget.cs"), "public sealed class Widget { public int Spin() => 1; }\n");
        File.WriteAllText(Path.Combine(_root, "notes.md"), "# Notes\nThe widget spins.\n");
        _ = Directory.CreateDirectory(Path.Combine(_root, "bin"));
        File.WriteAllText(Path.Combine(_root, "bin", "Skipped.cs"), "class Skipped {}");

        string dbPath = Path.Combine(_dir, "index.db");
        IDbContextFactory<AiDevDbContext> factory = SqliteContextFactory.Factory(dbPath);
        var init = new DatabaseInitializer(factory, new DatabaseLocation(dbPath), NullLogger<DatabaseInitializer>.Instance);
        IUnitOfWork uow = new UnitOfWork(factory, new WriteGate(TimeSpan.FromSeconds(5)), NullLogger<UnitOfWork>.Instance);
        var runtime = new SemanticIndexRuntime(init, new SemanticIndexService(uow, new HashingEmbedder()));
        _tools = new SemanticIndexTools(runtime);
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

    [Fact(Timeout = 60000)]
    public async Task IndexRepoSkipsBuildFoldersAndReportsChunks()
    {
        using JsonDocument doc = JsonDocument.Parse(await _tools.IndexRepo(_root));

        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(2, doc.RootElement.GetProperty("chunksTotal").GetInt32());
    }

    [Fact(Timeout = 60000)]
    public async Task IndexStatusCountsIndexedChunks()
    {
        _ = await _tools.IndexRepo(_root);

        using JsonDocument doc = JsonDocument.Parse(await _tools.IndexStatus(_root));

        Assert.Equal(2, doc.RootElement.GetProperty("chunks").GetInt32());
    }

    [Fact(Timeout = 60000)]
    public async Task SemanticGrepFindsIndexedFile()
    {
        _ = await _tools.IndexRepo(_root);

        using JsonDocument doc = JsonDocument.Parse(await _tools.SemanticGrep(_root, "public sealed class Widget", 3));

        JsonElement hits = doc.RootElement.GetProperty("hits");
        Assert.Equal("Widget.cs", hits[0].GetProperty("path").GetString());
    }

    [Fact(Timeout = 60000)]
    public async Task PausedIndexRefusesToRun()
    {
        _ = await _tools.IndexPause(true);

        using JsonDocument doc = JsonDocument.Parse(await _tools.IndexRepo(_root));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact(Timeout = 60000)]
    public async Task IndexFilesChangedReindexesAfterEdit()
    {
        _ = await _tools.IndexRepo(_root);
        File.WriteAllText(Path.Combine(_root, "Widget.cs"), "public sealed class Widget { public int Spin() => 2; }\n" + new string('\n', 70) + "// tail\n");

        using JsonDocument doc = JsonDocument.Parse(await _tools.IndexFilesChanged(_root));

        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("chunksEmbedded").GetInt32() >= 1);
    }

    /// <summary>Deterministic fake: hashes words into a small vector, so identical text gives identical vectors.</summary>
    private sealed class HashingEmbedder : IEmbedder
    {
        public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken ct = default)
        {
            IReadOnlyList<float[]> vectors = inputs.Select(text =>
            {
                var v = new float[64];
                foreach (string word in text.ToLowerInvariant().Split([' ', '\n', '\r', '\t', '{', '}', '(', ')', ';'], StringSplitOptions.RemoveEmptyEntries))
                {
                    v[(word.GetHashCode() & int.MaxValue) % v.Length] += 1f;
                }

                return v;
            }).ToList();
            return Task.FromResult(vectors);
        }
    }
}
