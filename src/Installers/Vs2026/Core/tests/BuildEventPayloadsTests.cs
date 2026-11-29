namespace AiDevHelpers.Installers.Vs2026.Core.Tests;

using AiDevHelpers.Installers.Vs2026.Core;
using Xunit;

public sealed class BuildEventPayloadsTests
{
    [Fact]
    public void Begin_carries_project_configuration_and_platform()
    {
        var payload = BuildEventPayloads.Begin("src\\Foo\\Foo.csproj", "Debug", "Any CPU");

        Assert.Equal("src\\Foo\\Foo.csproj", payload.Project);
        Assert.Equal("Debug", payload.Configuration);
        Assert.Equal("Any CPU", payload.Platform);
        Assert.Null(payload.Ok);
    }

    [Fact]
    public void Done_carries_the_success_flag_as_ok()
    {
        var ok = BuildEventPayloads.Done("src\\Foo\\Foo.csproj", "Release", "x64", success: true);
        var failed = BuildEventPayloads.Done("src\\Foo\\Foo.csproj", "Release", "x64", success: false);

        Assert.True(ok.Ok);
        Assert.False(failed.Ok);
        Assert.Equal("Release", ok.Configuration);
        Assert.Equal("x64", ok.Platform);
    }

    [Fact]
    public void Empty_names_pass_through_unchanged()
    {
        var payload = BuildEventPayloads.Begin(string.Empty, string.Empty, string.Empty);

        Assert.Equal(string.Empty, payload.Project);
    }
}

