using System.Diagnostics;
using System.Text.Json.Nodes;

namespace AiDevHelpers.MCP.Core.Tools;

/// <summary>Commits the plan files a plan action changed, in the repo at root, so every change is in git as it happens.</summary>
internal static class PlanGit
{
    private static readonly HashSet<string> ChangingActions = ["create", "approve", "implement", "set_status", "revise", "archive", "review", "context"];

    /// <summary>Adds the reply's commit (or commitWarning) to a successful plan change. Other replies, and repos that are not git work trees, pass through unchanged.</summary>
    internal static string Record(string root, string name, string action, int unit, string? status, string reply)
    {
        if (!ChangingActions.Contains(action))
        {
            return reply;
        }

        var json = JsonNode.Parse(reply) as JsonObject;
        if (json?["ok"]?.GetValue<bool>() != true)
        {
            return reply;
        }

        var message = action == "set_status" ? $"Plan {name}: unit {unit} {status}" : $"Plan {name}: {action}";
        var plans = Path.Combine(root, "docs", "plans");
        var paths = new[]
        {
            Path.Combine(plans, name + ".md"),
            Path.Combine(plans, "implement-" + name + ".md"),
            Path.Combine(plans, "archived", name + ".md"),
            Path.Combine(plans, "context-" + name + ".md"),
        };

        var outcome = Commit(root, message, paths);
        if (outcome is { Commit: { } sha })
        {
            json["commit"] = sha;
        }
        else if (outcome is { Warning: { } warning })
        {
            json["commitWarning"] = warning;
        }

        return json.ToJsonString();
    }

    private static (string? Commit, string? Warning)? Commit(string root, string message, string[] paths)
    {
        if (Git(root, ["rev-parse", "--is-inside-work-tree"]).Code != 0)
        {
            return null;
        }

        // Only the plan's own files: a new file is staged first, a removed one is staged as removed. Other uncommitted work is left alone.
        var specs = new List<string>();
        foreach (var path in paths)
        {
            var spec = Path.GetRelativePath(root, path).Replace('\\', '/');
            var tracked = Git(root, ["ls-files", "--error-unmatch", "--", spec]).Code == 0;
            if (File.Exists(path) || tracked)
            {
                specs.Add(spec);
            }
        }

        if (specs.Count == 0)
        {
            return null;
        }

        foreach (var spec in specs)
        {
            Git(root, ["add", "-A", "--", spec]);
        }

        if (string.IsNullOrWhiteSpace(Git(root, new[] { "status", "--porcelain", "--" }.Concat(specs)).Output))
        {
            return null;
        }

        var committed = Git(root, new[] { "commit", "-q", "-m", message, "--" }.Concat(specs));
        if (committed.Code != 0)
        {
            return (null, Strings.Format("PlanCommitFailed", committed.Error.Trim()));
        }

        return (Git(root, ["rev-parse", "--short", "HEAD"]).Output.Trim(), null);
    }

    private static (int Code, string Output, string Error) Git(string root, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error);
    }
}
