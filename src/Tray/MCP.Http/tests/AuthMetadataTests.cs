using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

public sealed class AuthMetadataTests
{
    private const string Base = "http://127.0.0.1:5058";

    [Fact]
    public void ResourceMatchesMcpUrlExactly()
    {
        var meta = AuthMetadata.ProtectedResource(Base);

        Assert.Equal("http://127.0.0.1:5058/mcp", meta.Resource);
    }

    [Fact]
    public void ProtectedResourceListsAuthServer()
    {
        var meta = AuthMetadata.ProtectedResource(Base);

        Assert.Equal(new[] { Base }, meta.AuthorizationServers);
        Assert.Equal(new[] { "header" }, meta.BearerMethodsSupported);
    }

    [Fact]
    public void AuthorizationServerAdvertisesS256()
    {
        var meta = AuthMetadata.AuthorizationServer(Base);

        Assert.Equal(new[] { "S256" }, meta.CodeChallengeMethodsSupported);
        Assert.Equal(Base, meta.Issuer);
        Assert.Equal(Base + "/authorize", meta.AuthorizationEndpoint);
        Assert.Equal(Base + "/token", meta.TokenEndpoint);
        Assert.Equal(Base + "/register", meta.RegistrationEndpoint);
    }

    [Fact]
    public void NoCimdAdvertised()
    {
        var meta = AuthMetadata.AuthorizationServer(Base);

        Assert.False(meta.ClientIdMetadataDocumentSupported);
    }

    [Fact]
    public void LocalhostAndLoopbackBothWork()
    {
        Assert.True(AuthMetadata.TryBuildBaseUrl("http", "localhost:3118", out var local));
        Assert.Equal("http://localhost:3118", local);
        Assert.True(AuthMetadata.TryBuildBaseUrl("http", "127.0.0.1:5058", out var loop));
        Assert.Equal("http://127.0.0.1:5058", loop);
    }

    [Theory]
    [InlineData("evil.com:5058")]
    [InlineData("localhost.evil.com")]
    [InlineData("[::1]:5058")]
    [InlineData("127.0.0.1:5058/mcp")]
    [InlineData("LOCALHOST:5058")]
    [InlineData("")]
    public void OtherHostsRejected(string host)
    {
        Assert.False(AuthMetadata.TryBuildBaseUrl("http", host, out _));
    }

    [Theory]
    [InlineData("ftp")]
    [InlineData("javascript")]
    public void OtherSchemesRejected(string scheme)
    {
        Assert.False(AuthMetadata.TryBuildBaseUrl(scheme, "127.0.0.1:5058", out _));
    }
}
