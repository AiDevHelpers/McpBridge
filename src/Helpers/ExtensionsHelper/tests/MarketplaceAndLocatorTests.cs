using AiDevHelpers.Helpers.ExtensionsHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ExtensionsHelper.Tests;

public sealed class MarketplaceAndLocatorTests
{
    // Shape the parser reads. Not captured from the live Marketplace endpoint; verify before relying on it.
    private const string Response =
        "{ \"results\": [ { \"extensions\": [ { \"extensionName\": \"tool\", " +
        "\"publisher\": { \"publisherName\": \"pub\", \"displayName\": \"Pub\" }, " +
        "\"shortDescription\": \"A tool\", \"displayName\": \"Tool\", " +
        "\"versions\": [ { \"version\": \"2.0.0\", \"files\": [ { \"assetType\": \"Microsoft.VisualStudio.Services.VSIXPackage\", " +
        "\"source\": \"https://example.test/tool.vsix\" } ] } ] } ] } ] }";

    [Fact]
    public void ParsesFirstMatchingExtensionFromResponse()
    {
        var ext = MarketplaceResponse.ParseExtension(Response, "pub.tool");

        Assert.NotNull(ext);
        Assert.Equal("pub.tool", ext!.Id);
        Assert.Equal("2.0.0", ext.Version);
        Assert.Equal("https://example.test/tool.vsix", ext.VsixUrl);
    }

    [Fact]
    public void ParseReturnsNullWhenIdNotInResponse()
    {
        Assert.Null(MarketplaceResponse.ParseExtension(Response, "pub.other"));
    }
}

public sealed class MarketplaceRealShapeTests
{
    // Shape of a live Visual Studio Marketplace response (MadsKristensen.BookmarkStudio, checked 2026-11-21):
    // the package is named "<Name>.vsix" and carries no generic VSIXPackage asset.
    private const string Response =
        "{\"results\":[{\"extensions\":[{\"extensionName\":\"BookmarkStudio\",\"publisher\":{\"publisherName\":\"MadsKristensen\"}," +
        "\"shortDescription\":\"Bookmarks\",\"displayName\":\"Bookmark Studio\",\"versions\":[{\"version\":\"1.0.99\",\"files\":[" +
        "{\"assetType\":\"art/glyphs.png\",\"source\":\"https://example.test/glyphs.png\"}," +
        "{\"assetType\":\"BookmarkStudio.vsix\",\"source\":\"https://example.test/BookmarkStudio.vsix\"}]}]}]}]}";

    [Fact]
    public void ReadsTheVsixPackageNamedByItsExtension()
    {
        var ext = MarketplaceResponse.ParseExtension(Response, "MadsKristensen.BookmarkStudio");

        Assert.NotNull(ext);
        Assert.Equal("1.0.99", ext!.Version);
        Assert.Equal("https://example.test/BookmarkStudio.vsix", ext.VsixUrl);
    }
}
