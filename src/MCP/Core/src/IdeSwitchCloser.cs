using System.Diagnostics;
using AiDevHelpers.Helpers.SourceControlHelper;
using AiDevHelpers.IdeHelpers.Core;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Closes the solutions that Visual Studio windows have open under a folder, saving their documents, and reopens them in the
/// same windows. VS Code is left open: it has no solution to close and reloads changed files itself. A solution that a
/// Visual Studio window shows but the bridge does not list is reported as unlisted and nothing is closed, so the switch is
/// refused rather than run under an open solution.
/// </summary>
internal sealed class IdeSwitchCloser(Func<IIdeBridge> bridge, Func<IReadOnlyList<string>>? windowTitles = null) : IIdeCloser
{
    private const string VisualStudio = "VisualStudio";

    public async Task<IdeClosed> CloseAsync(string folder, CancellationToken ct)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var open = bridge().ListRunning()
            .Where(i => i.Ide == VisualStudio && !string.IsNullOrWhiteSpace(i.SolutionPath)
                && Path.GetFullPath(i.SolutionPath).StartsWith(root, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var unlisted = UnlistedSolutions(folder, open);
        if (unlisted.Count > 0)
        {
            return new IdeClosed(null, _ => Task.FromResult<string?>(null), unlisted);
        }

        var closed = new List<VsInstance>();
        foreach (var instance in open)
        {
            var reply = BridgeReply.FromJson(await bridge().CallRawAsync("closeSolution", new { saveFirst = true, confirm = true }, instance.SolutionPath, ct, VisualStudio, instance.Pid));
            if (!reply.Ok)
            {
                return new IdeClosed(reply.Error, token => ReopenAsync(closed, token));
            }

            closed.Add(instance);
        }

        return new IdeClosed(null, token => ReopenAsync(closed, token));
    }

    // Solutions in the folder whose Visual Studio window is open by title, but which the bridge did not list.
    private IReadOnlyList<string> UnlistedSolutions(string folder, IReadOnlyCollection<VsInstance> open)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var listed = open.Select(i => Path.GetFileNameWithoutExtension(i.SolutionPath) ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var titles = (windowTitles ?? VisualStudioTitles)();
        return Directory.EnumerateFiles(folder, "*.sln").Concat(Directory.EnumerateFiles(folder, "*.slnx"))
            .Select(path => Path.GetFileNameWithoutExtension(path) ?? "")
            .Where(name => name.Length > 0 && !listed.Contains(name)
                && titles.Any(title => title.StartsWith(name + " - ", StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private static IReadOnlyList<string> VisualStudioTitles()
    {
        var titles = new List<string>();
        foreach (var process in Process.GetProcessesByName("devenv"))
        {
            using (process)
            {
                titles.Add(process.MainWindowTitle);
            }
        }

        return titles;
    }

    // The window has no solution now, so it is addressed by its process id alone.
    private async Task<string?> ReopenAsync(IReadOnlyList<VsInstance> closed, CancellationToken ct)
    {
        var failures = new List<string>();
        foreach (var instance in closed)
        {
            var reply = BridgeReply.FromJson(await bridge().CallRawAsync("openSolution", new { solutionPath = instance.SolutionPath }, null, ct, VisualStudio, instance.Pid));
            if (!reply.Ok)
            {
                failures.Add($"{instance.SolutionPath}: {reply.Error}");
            }
        }

        return failures.Count == 0 ? null : string.Join("; ", failures);
    }
}
