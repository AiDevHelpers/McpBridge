using System.IO;
using System.Linq;
using System.Text.Json;

namespace AiDevHelpers.Tray;

/// <summary>
/// The repo folders the tray has seen in an IDE instance, most recent first, kept in a small JSON file so the Settings tab can offer them.
/// </summary>
public sealed class RecentRepos
{
    private const int Limit = 50;
    private readonly string _path;

    public RecentRepos(string path) => _path = path;

    /// <summary>The default file: %ProgramData%\AiDevHelpers\recent-repos.json.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData", "AiDevHelpers", "recent-repos.json");

    /// <summary>Moves the repo to the front of the list (adding it if new) and saves the list.</summary>
    public void Add(string repoRoot)
    {
        var current = All();
        if (current.Count > 0 && string.Equals(current[0], repoRoot, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var list = current.Where(path => !string.Equals(path, repoRoot, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Insert(0, repoRoot);
        Save(list.Take(Limit).ToList());
    }

    /// <summary>The saved repo folders, most recent first. Empty when there is no file or it cannot be read.</summary>
    public IReadOnlyList<string> All()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return [];
            }

            return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private void Save(List<string> list)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(list));
    }
}
