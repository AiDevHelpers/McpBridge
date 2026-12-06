using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

public sealed class ElevatedStepArgsTests
{
    [Fact]
    public void Approve_keeps_the_chat_flag_so_it_takes_the_in_chat_path()
    {
        var (steps, approved) = ElevatedStepArgs.Split(["approve", @"C:\repo", "scripts/a.ps1", "--approved-in-chat"]);

        Assert.True(approved);
        Assert.Equal(["approve", @"C:\repo", "scripts/a.ps1", "--approved-in-chat"], steps);
    }

    [Fact]
    public void Approve_all_keeps_the_chat_flag()
    {
        var (steps, approved) = ElevatedStepArgs.Split(["approve-all", @"C:\repo", "--approved-in-chat"]);

        Assert.True(approved);
        Assert.Equal(["approve-all", @"C:\repo", "--approved-in-chat"], steps);
    }

    [Theory]
    [InlineData("register")]
    [InlineData("tools")]
    public void Other_steps_consume_the_chat_flag(string step)
    {
        var (steps, approved) = ElevatedStepArgs.Split([step, "--approved-in-chat"]);

        Assert.True(approved);
        Assert.Equal([step], steps);
    }

    [Fact]
    public void Without_the_flag_nothing_is_approved_and_the_steps_are_unchanged()
    {
        var (steps, approved) = ElevatedStepArgs.Split(["approve", @"C:\repo", "scripts/a.ps1"]);

        Assert.False(approved);
        Assert.Equal(["approve", @"C:\repo", "scripts/a.ps1"], steps);
    }
}
