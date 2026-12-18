namespace AiDevHelpers.Helpers.TerminalControl.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// Finds pwsh.exe for tests that launch it directly. A bare "pwsh" needs PATH to contain it, which a test host may not have.
/// Order: the PATH entries, then the fallback folders (PowerShell 7 install and the WindowsApps alias).
/// </summary>
internal static class PwshLocator
{
    private const string Exe = "pwsh.exe";

    /// <summary>The full path of pwsh.exe, from the real environment.</summary>
    public static string Find()
    {
        var programFiles = Environment.GetEnvironmentVariable("ProgramW6432") ?? "C:\\Program Files";
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var fallbacks = new[]
        {
            Path.Combine(programFiles, "PowerShell", "7"),
            Path.Combine(local, "Microsoft", "WindowsApps"),
        };
        return Find(Environment.GetEnvironmentVariable("PATH") ?? "", fallbacks, File.Exists);
    }

    /// <summary>Pure lookup: PATH entries first, then the fallback folders. Throws if pwsh.exe is in neither.</summary>
    public static string Find(string pathValue, IEnumerable<string> fallbackDirs, Func<string, bool> exists)
    {
        var dirs = pathValue.Split(';', StringSplitOptions.RemoveEmptyEntries).Concat(fallbackDirs).ToList();
        foreach (var dir in dirs)
        {
            var candidate = Path.Combine(dir, Exe);
            if (exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            $"{Exe} was not found in PATH or in: {string.Join(", ", dirs)}");
    }
}
