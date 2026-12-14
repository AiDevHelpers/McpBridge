using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ApprovalPromptTests
{
    [Theory]
    [InlineData("Low")]
    [InlineData("low")]
    public void A_low_danger_tool_is_not_called_dangerous(string level)
    {
        var text = ApprovalText.Prompt(level);

        Assert.DoesNotContain("dangerous", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Medium")]
    [InlineData("High")]
    [InlineData("")]
    [InlineData("unknown")]
    public void A_tool_above_low_or_with_no_level_keeps_the_dangerous_wording(string level)
    {
        var text = ApprovalText.Prompt(level);

        Assert.Contains("dangerous", text, StringComparison.OrdinalIgnoreCase);
    }
}
