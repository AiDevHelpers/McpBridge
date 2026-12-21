using AiDevHelpers.Helpers.CodeWorkHelper;
using Xunit;

namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

public sealed class OptionsTests
{
    [Fact]
    public void CodeWorkOptions_Defaults_MatchTheSourceConfig()
    {
        var options = new CodeWorkOptions();

        Assert.Equal(0.65, options.ConfidenceThreshold);
        Assert.Equal(0.55, options.ModelCallThreshold);
        Assert.Equal(30, options.MaxPlanSteps);
        Assert.True(options.RequireAnchorMatch);
        Assert.Equal(".aidevhelpers/backups", options.BackupPath);
    }
}
