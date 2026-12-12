using AiDevHelpers.MCP.Core.Services;

using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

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
    public void Unknown_edition_selects_nothing()
    {
        Assert.Null(DevenvLauncher.Select([Community, Insiders], "Enterprise"));
    }
}
