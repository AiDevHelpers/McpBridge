using System.Diagnostics;
using System.Text;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Builds retrieval cases from git history: a commit subject is the query, the files it added or modified that still exist are the answer.</summary>
public static class GitHistoryCaseBuilder
{
    private const char RecordSeparator = '\u001e';
    private const char FieldSeparator = '\u001f';

    public static IReadOnlyList<RetrievalCase> Build(string repoPath, int maxCases, int maxFilesPerCommit = 15)
    {
        var output = RunGit(repoPath, "log", "--no-merges", "--diff-filter=AMR", "--name-only", "--format=%x1e%H%x1f%s");
        var cases = new List<RetrievalCase>();

        foreach (var record in output.Split(RecordSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (cases.Count >= maxCases)
                break;

            var lines = record.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var head = lines[0].Split(FieldSeparator);
            if (head.Length != 2 || head[1].Length == 0)
                continue;

            var existing = lines.Skip(1).Where(path => File.Exists(Path.Combine(repoPath, path))).ToList();
            if (existing.Count == 0 || existing.Count > maxFilesPerCommit)
                continue;

            cases.Add(new RetrievalCase(head[0], head[1], existing));
        }

        return cases;
    }

    internal static string RunGit(string repoPath, params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = repoPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("core.quotepath=off");
        foreach (var arg in args)
            info.ArgumentList.Add(arg);

        using var process = Process.Start(info) ?? throw new InvalidOperationException(Strings.Get("GitNotStarted"));
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
            throw new InvalidOperationException(Strings.Format("GitFailed", error.Result.Trim()));

        return output;
    }
}
