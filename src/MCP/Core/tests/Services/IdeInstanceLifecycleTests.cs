using AiDevHelpers.MCP.Core.Services;

using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class IdeInstanceLifecycleTests
{
    [Fact]
    public void LaunchArguments_PassOnlyTheSolution_SoDevenvStartsANewInstance()
    {
        // devenv /edit hands the file to a running instance, so a second solution never gets its own instance.
        var args = IdeInstanceLifecycle.LaunchArguments(@"C:\scratch\Scratch.sln");

        Assert.Equal([@"C:\scratch\Scratch.sln"], args);
    }

    [Fact]
    public void IsReusable_RefusesAnInstanceOfAnotherEdition()
    {
        // The bug: a Community instance with the solution open was reused for an Insiders launch.
        const string community = @"C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\devenv.exe";
        const string insiders = @"C:\Program Files\Microsoft Visual Studio\18\Insiders\Common7\IDE\devenv.exe";

        Assert.False(IdeInstanceLifecycle.IsReusable(community, insiders));
    }

    [Fact]
    public void IsReusable_AcceptsAnInstanceOfTheSameEdition()
    {
        const string insiders = @"C:\Program Files\Microsoft Visual Studio\18\Insiders\Common7\IDE\devenv.exe";

        Assert.True(IdeInstanceLifecycle.IsReusable(@"c:\program files\microsoft visual studio\18\insiders\common7\ide\DEVENV.EXE", insiders));
    }

    [Fact]
    public void IsReusable_AcceptsAnInstanceWhosePathIsUnknown()
    {
        // The process path cannot be read (for example an elevated process); keep the previous reuse behaviour.
        Assert.True(IdeInstanceLifecycle.IsReusable(null, @"C:\devenv.exe"));
    }

    [Fact]
    public void IsStalled_TrueAfterTheWindowOfNotRespondingSamples()
    {
        // Samples are one per second, oldest first. Three in a row not responding is a stall.
        Assert.True(IdeInstanceLifecycle.IsStalled([true, false, false, false], 3));
    }

    [Fact]
    public void IsStalled_FalseWhenTheLastSamplesIncludeAResponse()
    {
        Assert.False(IdeInstanceLifecycle.IsStalled([false, false, true, false], 3));
    }

    [Fact]
    public void IsStalled_FalseBeforeTheWindowIsFull()
    {
        Assert.False(IdeInstanceLifecycle.IsStalled([false, false], 3));
    }
}
