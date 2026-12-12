using Microsoft.Data.Sqlite;

namespace AiDevHelpers.Data.Database.Sqlite.Maintenance;

/// <summary>On-demand checks and backups. Runs outside the app's connections; callers stop the service first when they need the file lock.</summary>
public static class DatabaseMaintenance
{
    /// <summary>Runs <c>PRAGMA integrity_check</c>. Returns "ok" for a sound file, otherwise the first problem found.</summary>
    public static async Task<string> IntegrityCheckAsync(string filePath, CancellationToken ct = default)
    {
        await using SqliteConnection conn = Open(filePath);
        await conn.OpenAsync(ct);
        await using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check;";
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>A consistent copy made with <c>VACUUM INTO</c>, which reads through WAL and so includes uncheckpointed pages.</summary>
    public static async Task BackupAsync(string filePath, string destination, CancellationToken ct = default)
    {
        if (File.Exists(destination))
        {
            throw new IOException($"Backup destination already exists: {destination}");
        }

        await using SqliteConnection conn = Open(filePath);
        await conn.OpenAsync(ct);
        await using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = $"VACUUM INTO '{Path.GetFullPath(destination).Replace("'", "''")}';";
        _ = await cmd.ExecuteNonQueryAsync(ct);
    }

    private static SqliteConnection Open(string filePath) =>
        new($"Data Source={Path.GetFullPath(filePath)};Mode=ReadOnly;Pooling=false");
}

