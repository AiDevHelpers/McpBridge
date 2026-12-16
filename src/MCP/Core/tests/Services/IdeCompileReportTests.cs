using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// <summary>The report-only compile check after a .cs edit: it never refuses the edit, it describes the build.</summary>
public sealed class IdeCompileReportTests
{
    [Fact]
    public void A_build_with_no_errors_reports_clean()
    {
        var reply = """{"ok":true,"result":{"count":0,"diagnostics":[]}}""";

        var text = IdeEditApplier.CompileSummary(reply);

        Assert.Contains("no errors", text);
    }

    [Fact]
    public void A_build_with_errors_reports_the_count_and_the_first_message()
    {
        var reply = """{"ok":true,"result":{"count":2,"diagnostics":[{"severity":"error","file":"F:\\x\\Program.cs","line":3,"column":5,"message":"CS1002: ; expected"},{"severity":"error","file":"F:\\x\\Program.cs","line":9,"column":1,"message":"CS1513: } expected"}]}}""";

        var text = IdeEditApplier.CompileSummary(reply);

        Assert.Contains("2", text);
        Assert.Contains("CS1002", text);
    }

    [Fact]
    public void A_failed_diagnostics_call_says_the_check_did_not_run()
    {
        var reply = """{"ok":false,"error":"No reply from the IDE within the timeout."}""";

        var text = IdeEditApplier.CompileSummary(reply);

        Assert.Contains("did not run", text);
    }
}
