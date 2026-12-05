using System.IO;
using AiDevHelpers.Helpers.LogHelper.Security;

namespace AiDevHelpers.Tray;

/// <summary>
/// The IDE output logs the Logs page can show. A running VS Code window reports its exthost folders (its <c>LogRoots</c>); each folder holds
/// <c>output_logging_*\N-name.log</c>. A channel is the prefix plus the file's full path. Every path is checked against the reported roots
/// with <see cref="PathGuard"/>, so a link or a path outside the roots is never read.
/// </summary>
public static class IdeLogChannels
{
    /// <summary>The start of an IDE channel name; the rest is the log file's full path.</summary>
    public const string Prefix = "ide:";

    /// <summary>The log files under the roots that pass the guard, in path order.</summary>
    public static IReadOnlyList<string> Files(IReadOnlyList<string> roots)
    {
        var files = new List<string>();
        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            try
            {
                foreach (var folder in Directory.EnumerateDirectories(root, "output_logging_*"))
                {
                    foreach (var file in Directory.EnumerateFiles(folder, "*.log"))
                    {
                        if (PathGuard.TryResolve(file, roots, out var canonical, out _) && canonical is not null)
                        {
                            files.Add(canonical);
                        }
                    }
                }
            }
            catch (IOException)
            {
                // The window closed while listing; the next refresh sees what is left.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return files.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(file => file, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The file a channel name stands for, or null when it is not an IDE channel or the guard refuses the path.</summary>
    public static string? Resolve(string channel, IReadOnlyList<string> roots)
    {
        if (!channel.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        return PathGuard.TryResolve(channel[Prefix.Length..], roots, out var canonical, out _) ? canonical : null;
    }
}
