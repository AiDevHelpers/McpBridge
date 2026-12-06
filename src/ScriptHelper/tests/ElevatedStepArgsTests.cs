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
    public void Running_elevated_with_the_chat_flag_drops_it_from_register_and_skips_the_console_question()
    {
        var (steps, confirmRegister) = ElevatedStepArgs.ForRunningElevated(["register", @"C:\repo", "--approved-in-chat"]);

        Assert.Equal(["register", @"C:\repo"], steps);
        Assert.False(confirmRegister);
    }

    [Fact]
    public void Running_elevated_without_the_chat_flag_still_asks_before_registering()
    {
        var (steps, confirmRegister) = ElevatedStepArgs.ForRunningElevated(["register", @"C:\repo"]);

        Assert.Equal(["register", @"C:\repo"], steps);
        Assert.True(confirmRegister);
    }

    [Fact]
    public void Running_elevated_keeps_the_flag_for_approve_and_approve_all()
    {
        Assert.Equal(["approve", @"C:\r", "a.ps1", "--approved-in-chat"], ElevatedStepArgs.ForRunningElevated(["approve", @"C:\r", "a.ps1", "--approved-in-chat"]).Steps);
        Assert.Equal(["approve-all", @"C:\r", "--approved-in-chat"], ElevatedStepArgs.ForRunningElevated(["approve-all", @"C:\r", "--approved-in-chat"]).Steps);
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
