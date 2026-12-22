using AiDevHelpers.Helpers.ExtensionsHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ExtensionsHelper.Tests;

public sealed class ExtensionsServiceVisualStudioTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ext-vs").FullName;

    private static readonly MarketplaceExtension Ext = new("pub.tool", "2.0.0", "Tool", "pub", "A tool", "https://example.test/tool.vsix");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class FakeIde : IExtensionIde
    {
        public List<string> Installs { get; } = [];
        public ExtensionInstallReply Reply { get; set; } = new(true, true, true, null);

        public Task<ExtensionInstallReply> InstallAsync(string vsixPath, CancellationToken ct)
        {
            Installs.Add(vsixPath);
            return Task.FromResult(Reply);
        }
    }

    private string Vsix(string content = "one")
    {
        var path = Path.Combine(_root, "tool.vsix");
        File.WriteAllText(path, content);
        return path;
    }

    private ExtensionsService Service(FakeRunner runner, FakeMarketplace market) => new(runner, market, _root);

    [Fact]
    public async Task A_Marketplace_extension_is_downloaded_and_installed_by_the_ide()
    {
        var runner = new FakeRunner();
        var market = new FakeMarketplace(Ext);
        var ide = new FakeIde();
        var service = Service(runner, market);
        var pending = await service.PlanAddAsync(ExtensionIde.VisualStudio, "pub.tool");

        var result = await service.ConfirmAddAsync(pending.Token, ide);

        Assert.Equal((true, true, true), (result.Ok, result.Pending, result.RestartRequired));
        Assert.Equal([Ext.VsixUrl], market.Downloads);
        Assert.EndsWith(".vsix", Assert.Single(ide.Installs));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task A_local_vsix_is_installed_without_a_download()
    {
        var market = new FakeMarketplace(null);
        var ide = new FakeIde();
        var service = Service(new FakeRunner(), market);
        var path = Vsix();
        var pending = await service.PlanAddAsync(ExtensionIde.VisualStudio, path);

        Assert.True((await service.ConfirmAddAsync(pending.Token, ide)).Ok);
        Assert.Equal([path], ide.Installs);
        Assert.Empty(market.Downloads);
    }

    [Fact]
    public async Task A_missing_file_is_refused_at_plan_time_and_a_changed_one_at_confirm()
    {
        var ide = new FakeIde();
        var service = Service(new FakeRunner(), new FakeMarketplace(null));
        await Assert.ThrowsAsync<ArgumentException>(() => service.PlanAddAsync(ExtensionIde.VisualStudio, Path.Combine(_root, "no.vsix")));
        var pending = await service.PlanAddAsync(ExtensionIde.VisualStudio, Vsix());
        Vsix("two");

        Assert.False((await service.ConfirmAddAsync(pending.Token, ide)).Ok);
        Assert.Empty(ide.Installs);
    }

    [Fact]
    public async Task A_planned_add_names_the_extension_it_would_install()
    {
        var path = Path.Combine(_root, "named.vsix");
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("extension.vsixmanifest").Open()))
        {
            writer.Write("""<PackageManifest xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011"><Metadata><Identity Id="Pub.Named" Version="1.2.0" /><DisplayName>Named Tool</DisplayName><Description>Does a thing.</Description></Metadata></PackageManifest>""");
        }

        var service = Service(new FakeRunner(), new FakeMarketplace(Ext));

        var local = await service.PlanAddAsync(ExtensionIde.VisualStudio, path);
        var market = await service.PlanAddAsync(ExtensionIde.VisualStudio, "pub.tool");
        var code = await service.PlanAddAsync(ExtensionIde.VsCode, "pub.ext");
        var unreadable = await service.PlanAddAsync(ExtensionIde.VisualStudio, Vsix());

        Assert.Equal(("Pub.Named", "Named Tool", "Does a thing.", "1.2.0"), (local.ExtensionId, local.DisplayName, local.Description, local.Version));
        Assert.Equal(("pub.tool", "Tool", "A tool", "2.0.0"), (market.ExtensionId, market.DisplayName, market.Description, market.Version));
        Assert.Equal("pub.ext", code.ExtensionId);
        Assert.Null(unreadable.ExtensionId);
        Assert.Equal(local, service.Planned(local.Token));
    }

    [Fact]
    public async Task The_ide_reply_error_is_reported()
    {
        var ide = new FakeIde { Reply = new(false, false, false, "already installed") };
        var service = Service(new FakeRunner(), new FakeMarketplace(null));
        var pending = await service.PlanAddAsync(ExtensionIde.VisualStudio, Vsix());

        var result = await service.ConfirmAddAsync(pending.Token, ide);

        Assert.False(result.Ok);
        Assert.Equal("already installed", result.Output);
    }

    [Fact]
    public async Task VsCode_updates_with_force()
    {
        var runner = new FakeRunner();
        var service = Service(runner, new FakeMarketplace(null));
        var pending = await service.PlanAddAsync(ExtensionIde.VsCode, "pub.tool");

        await service.ConfirmAddAsync(pending.Token);

        Assert.Equal("code --install-extension pub.tool --force", pending.Command);
        Assert.Equal(["code --install-extension pub.tool --force"], runner.Calls);
    }
}
