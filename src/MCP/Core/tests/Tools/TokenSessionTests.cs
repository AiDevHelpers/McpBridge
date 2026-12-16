using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>A git token works only in the session that planned it. Another session is refused and must plan again.</summary>
public sealed class TokenSessionTests
{
    [Fact]
    public void TokenPlannedInOneSession_IsRefusedInAnotherSession()
    {
        var token = "tok-" + Guid.NewGuid().ToString("N");
        SourceControlTools.BindToken(token, "session-a");

        Assert.NotNull(SourceControlTools.OwnerRefusal(token, "session-b"));
    }

    [Fact]
    public void TokenPlannedInOneSession_IsAcceptedInThatSession()
    {
        var token = "tok-" + Guid.NewGuid().ToString("N");
        SourceControlTools.BindToken(token, "session-a");

        Assert.Null(SourceControlTools.OwnerRefusal(token, "session-a"));
    }
}
