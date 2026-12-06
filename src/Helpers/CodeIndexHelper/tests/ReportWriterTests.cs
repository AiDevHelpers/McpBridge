using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class ReportWriterTests
{
    [Fact]
    public void ReportHasMetricsAndShortIdsOnly()
    {
        var id = new string('a', 40);
        var report = new RecallReport(10, 1, 0.5, 1.0, [new CaseResult(id, 2, 1, true)]);

        var markdown = ReportWriter.ToMarkdown("baseline", report);

        Assert.Contains("baseline", markdown);
        Assert.Contains("0.50", markdown);
        Assert.Contains("1.00", markdown);
        Assert.Contains(new string('a', 8), markdown);
        Assert.DoesNotContain(id, markdown);
    }
}
