using System.Globalization;
using System.Text;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>Writes a recall report as Markdown. It holds metrics and shortened commit ids only, never commit messages.</summary>
public static class ReportWriter
{
    private const int ShortIdLength = 8;

    public static string ToMarkdown(string retrieverName, RecallReport report)
    {
        var builder = new StringBuilder();
        Line(builder, Strings.Format("ReportTitle", retrieverName));
        Line(builder, string.Empty);
        Line(builder, Strings.Format("ReportSummary", report.Cases, report.K, Number(report.MeanRecall), Number(report.HitRate)));
        Line(builder, string.Empty);
        Line(builder, Strings.Get("ReportTableHeader"));
        Line(builder, Strings.Get("ReportTableRule"));

        foreach (var result in report.Results)
        {
            var shortId = result.Id[..Math.Min(ShortIdLength, result.Id.Length)];
            Line(builder, Strings.Format("ReportRow", shortId, result.Expected, result.Found));
        }

        return builder.ToString();
    }

    private static string Number(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static void Line(StringBuilder builder, string text) => builder.Append(text).Append('\n');
}
