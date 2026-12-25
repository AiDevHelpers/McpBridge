using System.ComponentModel;
using System.Text.Json;
using AiDevHelpers.Helpers.ConfigHelper;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using ModelContextProtocol.Server;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Finds real config file paths and reads them with secrets redacted. Reads are limited to allowed roots.</summary>
[ToolCategory("config")]
[McpServerToolType]
internal sealed class ConfigTools
{
    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Resolve the real path of a config file. Kinds: RemoteDebugger, LaunchSettings, AppSettings, UserSettings, SolutionSettings. " +
                 "LaunchSettings and AppSettings need projectPath. SolutionSettings needs solutionPath. " +
                 "Kind Settings returns the effective intercept and skill toggles, with the layer that set each one; the repo is the folder of solutionPath or projectPath.")]
    public static string ConfigResolve(
        [Description("Config kind: RemoteDebugger, LaunchSettings, AppSettings, UserSettings or SolutionSettings")] string kind,
        [Description("Optional: .csproj path or its folder")] string? projectPath = null,
        [Description("Optional: full path of the .sln")] string? solutionPath = null)
    {
        if (string.Equals(kind, SettingsKind, StringComparison.OrdinalIgnoreCase))
        {
            return SettingsView(RepoRootOf(solutionPath, projectPath), includeProblems: false);
        }

        if (!Enum.TryParse<ConfigFileKind>(kind, ignoreCase: true, out var parsed))
        {
            return Json(new { ok = false, error = Strings.Format("UnknownConfigKind", kind) });
        }

        var resolver = new ConfigPathResolver(new ConfigPathOptions { SolutionPath = solutionPath });
        var result = resolver.Resolve(parsed, projectPath);
        return Json(new { ok = result.Exists, kind = result.Kind.ToString(), path = result.Path, error = result.Error });
    }

    [McpServerTool(ReadOnly = true)]
    [SafeTool]
    [Description("Read a config file with secret values redacted. The file must lie under the solution folder, the project folder, " +
                 "the user profile, AppData, or a Remote Debugger search root.")]
    public static string ConfigRead(
        [Description("Full path of the file to read. Not needed when settings is true")] string? path = null,
        [Description("Optional: full path of the .sln, which adds its folder to the allowed roots")] string? solutionPath = null,
        [Description("Optional: .csproj path or folder, which adds its folder to the allowed roots")] string? projectPath = null,
        [Description("True returns the effective intercept and skill toggles, their layers and any problems in the settings files, instead of a file")] bool settings = false)
    {
        if (settings)
        {
            return SettingsView(RepoRootOf(solutionPath, projectPath), includeProblems: true);
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return Json(new { ok = false, error = Strings.Get("ConfigReadPathRequired") });
        }

        var options = new ConfigPathOptions { SolutionPath = solutionPath };
        var roots = new List<string> { options.UserRoot, options.AppDataRoot, options.LocalAppDataRoot };
        roots.AddRange(options.RemoteDebuggerSearchRoots);
        if (!string.IsNullOrWhiteSpace(solutionPath))
        {
            roots.Add(Path.GetDirectoryName(Path.GetFullPath(solutionPath))!);
        }

        if (!string.IsNullOrWhiteSpace(projectPath))
        {
            var full = Path.GetFullPath(projectPath);
            roots.Add(Path.HasExtension(full) ? Path.GetDirectoryName(full)! : full);
        }

        var result = ConfigReader.ReadRedacted(path, roots.Where(r => !string.IsNullOrWhiteSpace(r)));
        return Json(new { ok = result.Ok, content = result.Content, error = result.Error });
    }

    private const string SettingsKind = "Settings";

    /// <summary>The repo whose settings apply: the folder of the .sln, or of the project; null when neither is given.</summary>
    internal static string? RepoRootOf(string? solutionPath, string? projectPath)
    {
        if (!string.IsNullOrWhiteSpace(solutionPath))
        {
            return Path.GetDirectoryName(Path.GetFullPath(solutionPath));
        }

        if (!string.IsNullOrWhiteSpace(projectPath))
        {
            var full = Path.GetFullPath(projectPath);
            return Path.HasExtension(full) ? Path.GetDirectoryName(full) : full;
        }

        return null;
    }

    private static string SettingsView(string? repoRoot, bool includeProblems)
    {
        var globalPath = SettingsLocations.Global();
        var repoPath = repoRoot is null ? null : SettingsLocations.Repo(repoRoot);
        var resolver = new SettingsResolver(globalPath, repoPath);
        var settings = resolver.Explain().Select(row => new
        {
            key = row.Key,
            value = row.Value,
            source = row.Source.ToString().ToLowerInvariant(),
        });

        return includeProblems
            ? Json(new { ok = true, globalPath, repoPath, settings, problems = resolver.Current().Problems })
            : Json(new { ok = true, kind = SettingsKind, globalPath, repoPath, settings });
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
