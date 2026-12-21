using Xunit;

namespace AiDevHelpers.MCP.Http.Tests;

public sealed class RegistrationTraceTests
{
    [Fact]
    public void DetailNamesTheClientAndItsRedirectUris()
    {
        var detail = EndpointTrace.RegistrationDetail("{\"client_name\":\"Claude Code\",\"redirect_uris\":[\"http://localhost:3118\",\"https://evil.example/cb\"]}");

        Assert.Equal(" client_name=Claude Code redirect_uris=[http://localhost:3118, https://evil.example/cb]", detail);
    }

    [Fact]
    public void DetailOfAnUnreadableBodyIsEmpty()
    {
        Assert.Equal(" body=unreadable", EndpointTrace.RegistrationDetail("{ not json"));
    }
}
