using AiDevHelpers.Common;
using System.Diagnostics;

namespace AiDevHelpers.MCP.Core.Services;

/// <summary>Opens a solution in Visual Studio by launching devenv with the .sln path. Does not use the IDE bridge.</summary>
internal static class DevenvLauncher
{
    private const string VsWhere = @"C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe";

    /// <summary>One Visual Studio 18 install, as vswhere reports it.</summary>
    public sealed record VsInstall(string Path, string Version, bool Prerelease, string ChannelId);

    /// <summary>
    /// Picks the install for an edition. "Insiders" or "Preview" selects the prerelease install; "Community",
    /// "Professional", "Enterprise" or "Release" selects a stable install by name; null selects the newest stable install.
    /// </summary>
    public static VsInstall? Select(IReadOnlyList<VsInstall> installs, string? edition)
    {
        if (edition is null)
        {
            return installs.Where(i => !i.Prerelease).OrderByDescending(i => new Version(i.Version.Split('-')[0])).FirstOrDefault();
        }

        if (edition.Equals("Insiders", StringComparison.OrdinalIgnoreCase) || edition.Equals("Preview", StringComparison.OrdinalIgnoreCase))
        {
            return installs.Where(i => i.Prerelease).OrderByDescending(i => new Version(i.Version.Split('-')[0])).FirstOrDefault();
        }

        return installs.FirstOrDefault(i => !i.Prerelease && System.IO.Path.GetFileName(i.Path).Equals(edition, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The install chosen, and whether it is not the one asked for (the other edition was used).</summary>
    public sealed record SelectResult(VsInstall? Install, bool FellBack);

    /// <summary>Like <see cref="Select"/>, but when the asked-for edition is missing it falls back to the newest stable install and says so.</summary>
    public static SelectResult SelectWithFallback(IReadOnlyList<VsInstall> installs, string? edition)
    {
        var chosen = Select(installs, edition);
        if (chosen is not null || edition is null)
        {
            return new SelectResult(chosen, false);
        }

        var fallback = Select(installs, null);
        return new SelectResult(fallback, fallback is not null);
    }

    /// <summary>Finds devenv.exe of a Visual Studio 18 install (see <see cref="Select"/>), or null.</summary>
    public static string? Find(string? edition = null)
    {
        if (!File.Exists(VsWhere))
        {
            return null;
        }

        var psi = new ProcessStartInfo(VsWhere)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-all");
        psi.ArgumentList.Add("-prerelease");
        psi.ArgumentList.Add("-products");
        psi.ArgumentList.Add("*");
        psi.ArgumentList.Add("-version");
        psi.ArgumentList.Add("[18.0,19.0)");
        psi.ArgumentList.Add("-format");
        psi.ArgumentList.Add("json");

        using var process = Process.Start(psi);
        if (process is null)
        {
            return null;
        }

        var json = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        var options = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var installs = System.Text.Json.JsonSerializer.Deserialize<List<VsInstallJson>>(json, options)?
            .Select(j => new VsInstall(j.InstallationPath ?? string.Empty, j.InstallationVersion ?? "0.0", j.IsPrerelease, j.ChannelId ?? string.Empty))
            .ToList() ?? [];
        var chosen = Select(installs, edition);
        if (chosen is null)
        {
            return null;
        }

        var devenv = System.IO.Path.Combine(chosen.Path, "Common7", "IDE", "devenv.exe");
        return File.Exists(devenv) ? devenv : null;
    }

    private sealed class VsInstallJson
    {
        public string? InstallationPath { get; set; }
        public string? InstallationVersion { get; set; }
        public bool IsPrerelease { get; set; }
        public string? ChannelId { get; set; }
    }

    /// <summary>Starts the default devenv with no solution. Returns an error message, or null when the launch started.</summary>
    public static string? OpenEmpty()
    {
        var devenv = Find();
        if (devenv is null)
        {
            return Strings.Get("DevenvNotFound");
        }

        using var started = Process.Start(new ProcessStartInfo(devenv) { UseShellExecute = false, ArgumentList = { ActivityLogSwitch } });
        return null;
    }

    /// <summary>devenv's switch that writes the IDE activity log (ActivityLog.xml), which the UI-delay and bridge health reads need.</summary>
    public const string ActivityLogSwitch = "/log";

    /// <summary>Starts devenv with the solution. Returns an error message, or null when the launch started.</summary>
    public static string? Open(string solutionPath) => Open(solutionPath, out _);

    /// <summary>Like <see cref="Open(string)"/>, and also returns the pid of the devenv it started, when it knows it (an elevated launch does not).</summary>
    public static string? Open(string solutionPath, out int? pid)
    {
        pid = null;
        // The edition is the solution's repo override, then the global value (see EditionResolver).
        var edition = EditionResolver.ResolveForSolution(solutionPath, GlobalEdition.DefaultPath).Edition;
        var devenv = Find(edition);
        if (devenv is null)
        {
            return Strings.Get("DevenvNotFound");
        }

        // A solution with a project that needs administrator rights (or a user mode of always) is opened elevated, with one UAC prompt.
        if (AiDevHelpers.Common.ElevationPolicy.Decide(solutionPath).Elevated)
        {
            try
            {
                ElevatedLaunch.StartElevated(devenv, [solutionPath, ActivityLogSwitch]);
                return null;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                return ElevatedLaunch.IsDeclined(ex) ? Strings.Get("IdeUacDeclined") : ex.Message;
            }
        }

        using var started = Process.Start(new ProcessStartInfo(devenv) { UseShellExecute = false, ArgumentList = { solutionPath, ActivityLogSwitch } });
        pid = started?.Id;
        return null;
    }
}
