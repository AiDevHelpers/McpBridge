using System.Globalization;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Runs the baseline retriever over a repository's own history and writes the recall report.</summary>
public static class EvalRunner
{
    private const int DefaultK = 10;
    private const int DefaultMaxCases = 200;

    public static string PressEnterPrompt => Strings.Get("EvalPressEnter");

    /// <summary>Arguments: repoPath reportPath [k] [maxCases]. Returns 0 on success and 2 when the arguments are missing.</summary>
    public static int Run(string[] args, TextWriter output)
    {
        if (args.Length < 2)
        {
            output.WriteLine(Strings.Get("EvalUsage"));
            return 2;
        }

        var repoPath = args[0];
        var reportPath = args[1];
        var k = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : DefaultK;
        var maxCases = args.Length > 3 ? int.Parse(args[3], CultureInfo.InvariantCulture) : DefaultMaxCases;

        var cases = GitHistoryCaseBuilder.Build(repoPath, maxCases);
        var files = GitHistoryCaseBuilder.RunGit(repoPath, "ls-files")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var report = RecallEvaluator.Evaluate(new BaselineRetriever(files), cases, k);

        File.WriteAllText(reportPath, ReportWriter.ToMarkdown("baseline", report));
        output.WriteLine(Strings.Format("EvalWrote", reportPath, report.Cases));
        return 0;
    }
}
