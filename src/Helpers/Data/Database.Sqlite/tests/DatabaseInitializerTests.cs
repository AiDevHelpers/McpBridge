using AiDevHelpers.Data.Database;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace AiDevHelpers.Data.Database.Sqlite.Tests;

public sealed class DatabaseInitializerTests : IDisposable
{
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "init-" + Guid.NewGuid().ToString("N"));

    public DatabaseInitializerTests() => _ = Directory.CreateDirectory(_dir);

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

    private string DbPath => Path.Combine(_dir, "aidev.db");

    private DatabaseInitializer CreateInitializer(string path)
    {
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddAiDevSqlite(path);
        return services.BuildServiceProvider().GetRequiredService<DatabaseInitializer>();
    }

    [Fact]
    public async Task InitializeAsync_creates_the_file_and_applies_every_migration()
    {
        await CreateInitializer(DbPath).InitializeAsync();

        Assert.True(File.Exists(DbPath));
        using SqliteConnection conn = new($"Data Source={DbPath}");
        conn.Open();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory";
        Assert.True((long)cmd.ExecuteScalar()! >= 1);
    }

    [Fact]
    public async Task InitializeAsync_sets_wal_journal_mode()
    {
        await CreateInitializer(DbPath).InitializeAsync();

        using SqliteConnection conn = new($"Data Source={DbPath}");
        conn.Open();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode";
        Assert.Equal("wal", (string)cmd.ExecuteScalar()!);
    }

    [Fact]
    public async Task InitializeAsync_refuses_a_database_with_an_unknown_applied_migration()
    {
        await CreateInitializer(DbPath).InitializeAsync();
        using (SqliteConnection conn = new($"Data Source={DbPath}"))
        {
            conn.Open();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('20990101000000_FromTheFuture', '99.0.0')";
            _ = cmd.ExecuteNonQuery();
        }

        UnknownMigrationException ex = await Assert.ThrowsAsync<UnknownMigrationException>(() => CreateInitializer(DbPath).InitializeAsync());

        Assert.Contains("20990101000000_FromTheFuture", ex.MigrationIds);
    }

    [Fact]
    public async Task InitializeAsync_backs_up_a_non_empty_file_before_migrating()
    {
        using (SqliteConnection conn = new($"Data Source={DbPath}"))
        {
            conn.Open();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE legacy (id INTEGER)";
            _ = cmd.ExecuteNonQuery();
        }

        await CreateInitializer(DbPath).InitializeAsync();

        string[] backups = Directory.GetFiles(_dir, "aidev.db.bak-*");
        Assert.Single(backups);
    }
}

