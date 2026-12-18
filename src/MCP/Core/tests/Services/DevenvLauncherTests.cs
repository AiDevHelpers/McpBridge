using AiDevHelpers.Common;
using AiDevHelpers.MCP.Core.Services;

using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

public sealed class EditionResolverTests
{
    [Fact]
    public void Repo_value_beats_global_value()
    {
        var choice = EditionResolver.Resolve(repoValue: "Insiders", globalValue: "Normal");

        Assert.Equal("Insiders", choice.Edition);
        Assert.Equal(EditionSource.Repo, choice.Source);
    }

    [Fact]
    public void Global_value_is_used_when_the_repo_has_none()
    {
        var choice = EditionResolver.Resolve(repoValue: null, globalValue: "Insiders");

        Assert.Equal("Insiders", choice.Edition);
        Assert.Equal(EditionSource.Global, choice.Source);
    }

    [Fact]
    public void Normal_is_the_default_when_neither_is_set()
    {
        var choice = EditionResolver.Resolve(repoValue: null, globalValue: null);

        Assert.Null(choice.Edition);
        Assert.Equal(EditionSource.Default, choice.Source);
    }

    [Fact]
    public void Values_are_case_insensitive()
    {
        var choice = EditionResolver.Resolve(repoValue: null, globalValue: "insiders");

        Assert.Equal("Insiders", choice.Edition);
    }

    [Fact]
    public void A_number_falls_back_to_normal_with_a_warning()
    {
        var choice = EditionResolver.Resolve(repoValue: null, globalValue: "5");

        Assert.Null(choice.Edition);
        Assert.NotNull(choice.Warning);
    }

    [Fact]
    public void An_unknown_name_falls_back_to_normal_with_a_warning()
    {
        var choice = EditionResolver.Resolve(repoValue: "Foo", globalValue: null);

        Assert.Null(choice.Edition);
        Assert.NotNull(choice.Warning);
    }
}

public sealed class DevenvLauncherTests
{
    private static readonly DevenvLauncher.VsInstall Community = new(@"C:\VS\18\Community", "18.12.12430.321", Prerelease: false, ChannelId: "VisualStudio.18.Release");
    private static readonly DevenvLauncher.VsInstall Insiders = new(@"C:\VS\18\Insiders", "18.14.12504.191", Prerelease: true, ChannelId: "VisualStudio.18.Preview");

    [Fact]
    public void Insiders_edition_selects_the_prerelease_install()
    {
        var chosen = DevenvLauncher.Select([Community, Insiders], "Insiders");

        Assert.Equal(Insiders.Path, chosen?.Path);
    }

    [Fact]
    public void No_edition_selects_the_newest_stable_install()
    {
        var chosen = DevenvLauncher.Select([Community, Insiders], null);

        Assert.Equal(Community.Path, chosen?.Path);
    }

    [Fact]
    public void Community_edition_selects_the_stable_install_even_when_prerelease_is_newer()
    {
        var chosen = DevenvLauncher.Select([Community, Insiders], "Community");

        Assert.Equal(Community.Path, chosen?.Path);
    }

    [Fact]
    public void Missing_insiders_falls_back_to_the_stable_install_and_says_so()
    {
        var result = DevenvLauncher.SelectWithFallback([Community], "Insiders");

        Assert.Equal(Community.Path, result.Install?.Path);
        Assert.True(result.FellBack);
    }

    [Fact]
    public void Installed_edition_does_not_fall_back()
    {
        var result = DevenvLauncher.SelectWithFallback([Community, Insiders], "Insiders");

        Assert.Equal(Insiders.Path, result.Install?.Path);
        Assert.False(result.FellBack);
    }

    [Fact]
    public void Unknown_edition_selects_nothing()
    {
        Assert.Null(DevenvLauncher.Select([Community, Insiders], "Enterprise"));
    }
}
