using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace AiDevHelpers.Tray;

/// <summary>One hook of a repo, as the repo's scripts/install-hooks.js reports it.</summary>
public sealed record RepoHook(string Name, string Event, bool Installed);

/// <summary>
/// Shows, installs or removes a repo's hooks by running its scripts/install-hooks.js with node. The script edits the user's settings.json,
/// and an entry is matched by path, so the last repo installed replaces the others' entries.
/// </summary>
public static class HookMenu
{
    public const string ScriptRelativePath = "scripts/install-hooks.js";

    /// <summary>The roots that ship the installer.</summary>
    public static IReadOnlyList<string> ReposWithInstaller(IEnumerable<string> roots) =>
        roots.Where(root => File.Exists(Path.Combine(root, "scripts", "install-hooks.js"))).ToList();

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

    public static async Task<IReadOnlyList<RepoHook>> StatusAsync(string repo, CancellationToken ct) =>
        Parse(await RunAsync(repo, "status", ct).ConfigureAwait(false));

    public static async Task<IReadOnlyList<RepoHook>> SetAsync(string repo, bool install, CancellationToken ct) =>
        Parse(await RunAsync(repo, install ? "install" : "remove", ct).ConfigureAwait(false));

    private static async Task<string> RunAsync(string repo, string action, CancellationToken ct)
    {
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(Path.Combine(repo, ScriptRelativePath));
        start.ArgumentList.Add(action);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("node did not start");
        var output = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        return output;
    }
}