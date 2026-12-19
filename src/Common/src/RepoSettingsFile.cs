using System.Security.Cryptography;
using System.Text;

namespace AiDevHelpers.Common;

/// <summary>
/// The repo's <c>.aidevhelpers</c> files, shared by the MCP server (reads them) and Script Helper (binds an approval to them),
/// so both compute the same hash for the same file.
/// </summary>
/// <summary>Where a Visual Studio edition value came from.</summary>
public enum EditionSource { Repo, Global, Default }

/// <summary>The resolved edition: null means Normal (the newest stable install); "Insiders" means the prerelease install.</summary>
public sealed record EditionChoice(string? Edition, EditionSource Source, string? Warning);

/// <summary>Resolves the Visual Studio edition: the repo value, then the global value, then Normal. Values are case-insensitive.</summary>
public static class EditionResolver
{
    /// <summary>The edition for a solution: its repo's override (found from the solution's folder), then the global value in <paramref name="globalPath"/>, then Normal.</summary>
    public static EditionChoice ResolveForSolution(string solutionPath, string globalPath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(solutionPath));
        var repo = RepoSettingsFile.FindRepoRootFromFolder(folder);
        var repoValue = repo is null ? null : RepoOverrides.ReadEdition(repo);
        return Resolve(repoValue, GlobalEdition.Read(globalPath));
    }

    public static EditionChoice Resolve(string? repoValue, string? globalValue)
    {
        if (repoValue is not null)
        {
            return Parse(repoValue, EditionSource.Repo);
        }

        if (globalValue is not null)
        {
            return Parse(globalValue, EditionSource.Global);
        }

        return new EditionChoice(null, EditionSource.Default, null);
    }

    private static EditionChoice Parse(string value, EditionSource source)
    {
        var trimmed = value.Trim();
        if (trimmed.Equals("Normal", StringComparison.OrdinalIgnoreCase))
        {
            return new EditionChoice(null, source, null);
        }

        if (trimmed.Equals("Insiders", StringComparison.OrdinalIgnoreCase))
        {
            return new EditionChoice("Insiders", source, null);
        }

        return new EditionChoice(null, EditionSource.Default, $"Visual Studio edition '{value}' is not Normal or Insiders; Normal used.");
    }
}

/// <summary>
/// The machine-wide Visual Studio edition in <c>%ProgramData%\AiDevHelpers\settings.json</c>. The tray writes it through the
/// service pipe (the user cannot write ProgramData); the MCP server and the service read it. Writes keep other keys.
/// </summary>
public static class GlobalEdition
{
    private const string EditionKey = "visualStudioEdition";

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AiDevHelpers", "settings.json");

    /// <summary>The saved global edition, or null when none is saved.</summary>
    public static string? Read(string path)
    {
        try
        {
            if (File.Exists(path) && System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path)) is System.Text.Json.Nodes.JsonObject root
                && root[EditionKey] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var edition))
            {
                return edition;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // Unusable: no global edition.
        }

        return null;
    }

    /// <summary>Saves the global edition, keeping other keys.</summary>
    public static void Write(string path, string edition)
    {
        System.Text.Json.Nodes.JsonObject root = new();
        if (File.Exists(path) && System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path)) is System.Text.Json.Nodes.JsonObject existing)
        {
            root = existing;
        }

        root[EditionKey] = edition;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString());
    }
}

/// <summary>
/// Per-repo overrides in <c>&lt;repo root&gt;\.aidevhelpers\settings.json</c>. The file is committed with the repo; writes keep keys
/// this code does not know about.
/// </summary>
public static class RepoOverrides
{
    private const string EditionKey = "visualStudioEdition";

    public static string PathFor(string repoRoot) => Path.Combine(repoRoot, ".aidevhelpers", "settings.json");

    /// <summary>The saved Visual Studio edition for the repo, or null when none is saved.</summary>
    public static string? ReadEdition(string repoRoot)
    {
        var path = PathFor(repoRoot);
        try
        {
            if (File.Exists(path) && System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path)) is System.Text.Json.Nodes.JsonObject root
                && root[EditionKey] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var edition))
            {
                return edition;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // Unusable: no override.
        }

        return null;
    }

    /// <summary>Saves the edition for the repo, keeping other keys. A null edition removes the override.</summary>
    public static void WriteEdition(string repoRoot, string? edition)
    {
        var path = PathFor(repoRoot);
        System.Text.Json.Nodes.JsonObject root = new();
        if (File.Exists(path) && System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path)) is System.Text.Json.Nodes.JsonObject existing)
        {
            root = existing;
        }

        if (edition is null)
        {
            root.Remove(EditionKey);
        }
        else
        {
            root[EditionKey] = edition;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString());
    }
}

public static class RepoSettingsFile
{
    public const string FolderName = ".aidevhelpers";
    public const string SettingsFileName = "settings.json";
    public const string UserFileName = "user.json";

    private const string UserFileIgnoreLine = ".aidevhelpers/user.json";

    /// <summary>The nearest folder at or above <paramref name="folder"/> with a <c>.git</c> folder or file (a worktree or submodule has a file), or null.</summary>
    public static string? FindRepoRootFromFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return null;

        for (var dir = Path.GetFullPath(folder); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            var git = Path.Combine(dir, ".git");
            if (Directory.Exists(git) || File.Exists(git))
                return dir;
        }

        return null;
    }

    public static string SettingsPath(string repoRoot) => Path.Combine(repoRoot, FolderName, SettingsFileName);

    public static string UserFilePath(string repoRoot) => Path.Combine(repoRoot, FolderName, UserFileName);

    /// <summary>
    /// SHA-256 (hex) of a file with a leading BOM removed and line endings turned into LF, so a checkout on another platform
    /// or an editor that adds a BOM does not change the hash.
    /// </summary>
    public static string Hash(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        var text = Encoding.UTF8.GetString(bytes, start, bytes.Length - start).Replace("\r\n", "\n");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    /// Edits this user's <c>user.json</c> in place: reads it (an empty object when missing), lets <paramref name="edit"/> change
    /// the keys it owns, and writes it back, so every other key survives. A file that is not valid JSON is not overwritten.
    /// Adds the file to .gitignore.
    /// </summary>
    public static void UpdateUserFile(string repoRoot, Action<System.Text.Json.Nodes.JsonObject> edit)
    {
        var path = UserFilePath(repoRoot);
        System.Text.Json.Nodes.JsonObject root;
        if (File.Exists(path))
        {
            try
            {
                root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path)) as System.Text.Json.Nodes.JsonObject
                    ?? throw new IOException($"{path} is not a JSON object; fix or remove it first.");
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new IOException($"{path} is not valid JSON; fix or remove it first.", ex);
            }
        }
        else
        {
            root = new System.Text.Json.Nodes.JsonObject();
        }

        edit(root);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
        File.Move(temp, path, overwrite: true);
        EnsureUserFileGitIgnored(repoRoot);
    }

    /// <summary>Adds <c>.aidevhelpers/user.json</c> to the repo's .gitignore when it is not already listed.</summary>
    public static void EnsureUserFileGitIgnored(string repoRoot)
    {
        var path = Path.Combine(repoRoot, ".gitignore");
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : [];
        if (lines.Contains(UserFileIgnoreLine))
        {
            return;
        }

        lines.Add(UserFileIgnoreLine);
        File.WriteAllText(path, string.Join('\n', lines) + "\n");
    }
}
