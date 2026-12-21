using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace AiDevHelpers.Tray;

/// <summary>One hook, as the shared installer reports it.</summary>
public sealed record RepoHook(string Name, string Event, bool Installed);

/// <summary>
/// Shows, installs or removes the hooks by running the shared installer (~/.claude/hooks/install-hooks.js) with node. The installer
/// edits the user's settings.json. Nothing here depends on a repo: the installer is copied to the shared folder on first install.
/// </summary>
public static class HookMenu
{
    /// <summary>The shared installer under a user's home folder.</summary>
    public static string InstallerPath(string homeDir) => Path.Combine(homeDir, ".claude", "hooks", "install-hooks.js");

    public static bool IsInstalled() => IsInstalled(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    public static bool IsInstalled(string homeDir) => File.Exists(InstallerPath(homeDir));

    /// <summary>Reads the installer's JSON. An error report from the installer throws with its message.</summary>
    public static IReadOnlyList<RepoHook> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("error", out var error))
        {
            throw new InvalidOperationException(error.GetString());
        }

        return doc.RootElement.GetProperty("hooks").EnumerateArray()
            .Select(hook => new RepoHook(
                hook.GetProperty("name").GetString()!,
                hook.GetProperty("event").GetString()!,
                hook.GetProperty("installed").GetBoolean()))
            .ToList();
    }

    public static async Task<IReadOnlyList<RepoHook>> StatusAsync(CancellationToken ct) =>
        Parse(await RunAsync("status", ct).ConfigureAwait(false));

    public static async Task<IReadOnlyList<RepoHook>> SetAsync(bool install, CancellationToken ct) =>
        Parse(await RunAsync(install ? "install" : "remove", ct).ConfigureAwait(false));

    private static async Task<string> RunAsync(string action, CancellationToken ct)
    {
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(InstallerPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        start.ArgumentList.Add(action);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("node did not start");
        var output = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        return output;
    }
}
