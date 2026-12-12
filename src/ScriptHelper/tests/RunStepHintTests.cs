using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

/// <summary>A setup step that did not finish says the exact command to run once the person has agreed in chat.</summary>
public sealed class RunStepHintTests
{
    [Fact]
    public void Register_names_the_register_command_with_the_chat_flag()
    {
        var hint = RunStepHint.For(RunStep.Register, @"F:\r", "scripts/a.ps1", []);

        Assert.Contains(@"scripthelper register F:\r --approved-in-chat", hint);
    }

    [Fact]
    public void Approve_names_the_approve_command_with_the_script()
    {
        var hint = RunStepHint.For(RunStep.Approve, @"F:\r", "scripts/a.ps1", []);

        Assert.Contains(@"scripthelper approve F:\r scripts/a.ps1 --approved-in-chat", hint);
    }

    [Fact]
    public void Allow_script_names_the_allow_command_with_the_arguments()
    {
        var hint = RunStepHint.For(RunStep.AllowScript, @"F:\r", "scripts/a.ps1", ["-X", "1"]);

        Assert.Contains("scripthelper allow-script", hint);
        Assert.Contains("scripts/a.ps1 -X 1", hint);
    }

    [Fact]
    public void Every_hint_says_to_get_the_yes_in_chat_and_run_again()
    {
        var hint = RunStepHint.For(RunStep.Register, "r", "s", []);

        Assert.Contains("agrees in chat", hint);
        Assert.Contains("run the script again", hint);
        Assert.DoesNotContain("elev ", hint);
    }
}
