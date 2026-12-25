using AiDevHelpers.Helpers.ConfigHelper.Settings;
using Xunit;

namespace AiDevHelpers.Helpers.ConfigHelper.Tests;

public sealed class PlanConcurrencyTests
{
    [Theory]
    [InlineData("1", 1)]
    [InlineData("8", 8)]
    [InlineData("3", 3)]
    public void Parse_accepts_whole_numbers_from_1_to_8(string value, int expected)
    {
        Assert.Equal(expected, PlanConcurrency.Parse(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("0")]
    [InlineData("9")]
    [InlineData("-1")]
    [InlineData("4.5")]
    [InlineData("many")]
    public void Parse_gives_the_default_for_anything_else(string? value)
    {
        Assert.Equal(4, PlanConcurrency.Parse(value));
    }

    [Fact]
    public void Min_is_1_max_is_8_and_default_is_4()
    {
        Assert.Equal(1, PlanConcurrency.Min);
        Assert.Equal(8, PlanConcurrency.Max);
        Assert.Equal(4, PlanConcurrency.Default);
    }
}
