using AiDevHelpers.Helpers.SourceControlHelper;
using AiDevHelpers.IdeHelpers.Core;
using AiDevHelpers.MCP.Core.Services;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>
/// Closes the solutions that Visual Studio windows have open under a folder, saving their documents, and reopens them in the
/// same windows. VS Code is left open: it has no solution to close and reloads changed files itself.
/// </summary>
internal sealed class IdeSwitchCloser(Func<IIdeBridge> bridge) : IIdeCloser
{
    private const string VisualStudio = "VisualStudio";

    public async Task<IdeClosed> CloseAsync(string folder, CancellationToken ct)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var open = bridge().ListRunning()
            .Where(i => i.Ide == VisualStudio && !string.IsNullOrWhiteSpace(i.SolutionPath)
                && Path.GetFullPath(i.SolutionPath).StartsWith(root, StringComparison.OrdinalIgnoreCase))
            .ToList();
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
