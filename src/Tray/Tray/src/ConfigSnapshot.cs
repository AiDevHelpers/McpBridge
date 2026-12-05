using System.IO;
using AiDevHelpers.Helpers.ConfigHelper;
using AiDevHelpers.Helpers.ConfigHelper.Settings;

namespace AiDevHelpers.Tray;

/// <summary>One config file the Config page shows: its label, where it is, and where it is when it is not.</summary>
public sealed record ConfigTarget(string Label, string Path);

/// <summary>What the Config page reads: the files, and the folders the reader may open them from.</summary>
public sealed record ConfigPlan(IReadOnlyList<ConfigTarget> Targets, IReadOnlyList<string> Roots);

/// <summary>One file's result. Content is redacted by ConfigReader; Error is set when the file was not read.</summary>
public sealed record ConfigFileEntry(string Label, string Path, bool Readable, string? Content, string? Error);

/// <summary>Every file on the page at one moment.</summary>
public sealed record ConfigSnapshot(DateTime At, IReadOnlyList<ConfigFileEntry> Files);

/// <summary>Reads each target through ConfigReader, so secrets are masked and files outside the roots are refused.</summary>
public static class ConfigSnapshotBuilder
{
    public static ConfigSnapshot Build(IReadOnlyList<ConfigTarget> targets, IReadOnlyList<string> roots, DateTime at)
    {
        var files = targets
            .Select(target =>
            {
                var result = ConfigReader.ReadRedacted(target.Path, roots);
                return new ConfigFileEntry(target.Label, target.Path, result.Ok, result.Content, result.Error);
            })
            .ToList();
        return new ConfigSnapshot(at, files);
    }

    /// <summary>A text that changes when any file's state or redacted content changes. Used to skip unchanged snapshots.</summary>
    public static string Signature(ConfigSnapshot snapshot) =>
        string.Join("\n", snapshot.Files.Select(file => $"{file.Path}|{file.Readable}|{file.Error}|{file.Content}"));
}

/// <summary>Works out which files the Config page shows: the global and user settings, and for each open solution its repo file and its .vsconfig.</summary>
public static class ConfigTargets
{
    public static ConfigPlan Plan(IEnumerable<string> solutionPaths, string globalSettingsPath, ConfigPathOptions options)
    {
        var targets = new List<ConfigTarget> { new("Global settings", globalSettingsPath) };
        var roots = new List<string>
        {
            Path.GetDirectoryName(globalSettingsPath)!,
            options.AppDataRoot,
            options.LocalAppDataRoot,
        };

        var user = new ConfigPathResolver(options).Resolve(ConfigFileKind.UserSettings);
        if (user.Path is not null)
        {
            targets.Add(new ConfigTarget("User settings", user.Path));
        }

        foreach (var solution in solutionPaths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var repo = Path.GetDirectoryName(solution)!;
            var name = Path.GetFileNameWithoutExtension(solution);
            roots.Add(repo);
            targets.Add(new ConfigTarget($"Repo settings ({name})", SettingsLocations.Repo(repo)));

            var vsconfig = Path.Combine(repo, ".vsconfig");
            if (File.Exists(vsconfig))
            {
                targets.Add(new ConfigTarget($"Solution settings ({name})", vsconfig));
            }
        }

        return new ConfigPlan(targets, roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }
}
