using AiDevHelpers.Common;
using System.Diagnostics;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Files the index never reads: secret holders, environment-specific settings, and anything git ignores.</summary>
public static class IndexFilter
{
    private static readonly string[] ExcludedExtensions = [".pfx", ".pem"];

    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(30);

    public static bool IsExcluded(string path)
    {
        var name = Path.GetFileName(path);
        if (name.Equals(".env", StringComparison.OrdinalIgnoreCase) || name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase))
            return true;

        if (name.Equals("secrets.json", StringComparison.OrdinalIgnoreCase))
            return true;

        if (ExcludedExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
            return true;

        // appsettings.json is read; appsettings.<environment>.json often carries real values and is not.
        return name.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            && !name.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The files git ignores (by .gitignore and friends). Not a git work tree, or git missing: none.</summary>
    public static IReadOnlySet<string> GitIgnored(IReadOnlyCollection<string> files, string workFolder)
    {
        if (files.Count == 0)
            return new HashSet<string>();

        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = workFolder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // -z reads and writes NUL-separated paths, so backslashes are not quoted.
        foreach (var arg in new[] { "check-ignore", "--stdin", "-z" })
            info.ArgumentList.Add(arg);

        try
        {
            using var process = Process.Start(info)!;
            // git answers while it is still reading, so both output pipes are drained before the input is written, and the
            // write runs beside the wait so the timeout covers it too.
            var error = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEndAsync();
            var input = process.StandardInput;
            var paths = string.Join('\0', files) + "\0";
            _ = Task.Run(() =>
            {
                try
                {
                    input.Write(paths);
                    input.Close();
                }
                catch (IOException)
                {
                    // git exited or was stopped before it read everything; its exit code tells the caller.
                }
            });
            if (!process.WaitForExit(GitTimeout))
            {
                ProcessStopper.Kill(process, "git history read timed out");
                return new HashSet<string>();
            }

            _ = error.Result;
            return process.ExitCode == 0
                ? output.Result.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new HashSet<string>();
        }
    }
}
