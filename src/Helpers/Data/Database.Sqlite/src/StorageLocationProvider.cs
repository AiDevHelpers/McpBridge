namespace AiDevHelpers.Data.Database.Sqlite;

/// <summary>Resolved database file location.</summary>
public sealed record DatabaseLocation(string FilePath);

/// <summary>
///     Chooses the data folder: the <c>AIDEVHELPERS_DATA_DIR</c> environment variable, else
///     <c>%ProgramData%\AiDevHelpers</c>. An explicit path always wins. Installer registry values are not read yet.
/// </summary>
public static class StorageLocationProvider
{
    public const string DataDirEnvVar = "AIDEVHELPERS_DATA_DIR";
    public const string DatabaseFileName = "aidev.db";

    public static string ResolveDataDirectory()
    {
        string? fromEnv = Environment.GetEnvironmentVariable(DataDirEnvVar);
        return string.IsNullOrWhiteSpace(fromEnv)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers")
            : fromEnv;
    }

    public static string ResolveDatabasePath(string? explicitPath = null) =>
        explicitPath ?? Path.Combine(ResolveDataDirectory(), DatabaseFileName);
}

