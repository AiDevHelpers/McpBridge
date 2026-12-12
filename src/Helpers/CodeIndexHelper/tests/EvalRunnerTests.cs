using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class EvalRunnerTests
{
    [Fact]
    public void WritesReportWithMetricsAndNoCommitSubjects()
    {
        using var repo = new TempGitRepo();
        repo.Commit("subject that must never reach the report", ("auth/ring.txt", "1"));
        var reportPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        var output = new StringWriter();

        try
        {
            var exit = EvalRunner.Run([repo.RepoPath, reportPath, "5", "10"], output);

            Assert.Equal(0, exit);
            var markdown = File.ReadAllText(reportPath);
            Assert.Contains("Cases: 1", markdown);
            Assert.DoesNotContain("subject that must never reach the report", markdown);
            Assert.DoesNotContain("subject that must never reach the report", output.ToString());
        }
        finally
        {
            File.Delete(reportPath);
        }
    }

    [Fact]
    public void MissingArgumentsPrintUsage()
    {
        var output = new StringWriter();

        var exit = EvalRunner.Run([], output);

        Assert.Equal(2, exit);
        Assert.Contains("Usage", output.ToString());
    }
}
