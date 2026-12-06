namespace AiDevHelpers.Data.Database.Sqlite;

/// <summary>The file records migrations this build does not contain (for example, written by a newer build).</summary>
public sealed class UnknownMigrationException(IReadOnlyList<string> migrationIds)
    : Exception($"Database has migrations this build does not know: {string.Join(", ", migrationIds)}. Move the file aside and restart.")
{
    public IReadOnlyList<string> MigrationIds { get; } = migrationIds;
}

