using Microsoft.Data.Sqlite;
using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class StorageCutoverTests : IDisposable
{
    private readonly FixtureSolution _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void Open_rebuilds_a_file_written_by_the_raw_store()
    {
        string path = _fixture.DbPath;
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (SqliteConnection raw = new($"Data Source={path}"))
        {
            raw.Open();
            using SqliteCommand cmd = raw.CreateCommand();
            cmd.CommandText = "CREATE TABLE solutions (id INTEGER PRIMARY KEY, path TEXT NOT NULL UNIQUE COLLATE NOCASE); INSERT INTO solutions(path) VALUES ('old'); PRAGMA user_version=4;";
            _ = cmd.ExecuteNonQuery();
        }

        using (CodeIndex.Open(path))
        {
        }

        using SqliteConnection check = new($"Data Source={path}");
        check.Open();
        using SqliteCommand history = check.CreateCommand();
        history.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory";
        Assert.True((long)history.ExecuteScalar()! >= 1);
        using SqliteCommand rows = check.CreateCommand();
        rows.CommandText = "SELECT COUNT(*) FROM solutions";
        Assert.Equal(0L, (long)rows.ExecuteScalar()!);
    }
}
