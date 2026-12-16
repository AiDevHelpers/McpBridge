using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

// The live sessions by id, found by owner: the newest one wins, and forgetting a session leaves the others alone.
public sealed class OwnerIndexTests
{
    private static string SameOwner(string sessionId) => "abc";

    [Fact]
    public void TheNewestSessionWithAnOwnerIsFound()
    {
        var index = new OwnerIndex<string>();
        index.Remember("old", "old-server");
        index.Remember("new", "new-server");

        Assert.Equal("new-server", index.FindForOwner("abc", SameOwner));
    }

    [Fact]
    public void ForgettingTheNewestLeavesTheOlderOne()
    {
        var index = new OwnerIndex<string>();
        index.Remember("old", "old-server");
        index.Remember("new", "new-server");

        index.Forget("new");

        Assert.Equal("old-server", index.FindForOwner("abc", SameOwner));
    }

    [Fact]
    public void ASessionWithAnotherOwnerIsNotFound()
    {
        var index = new OwnerIndex<string>();
        index.Remember("s1", "server");

        Assert.Null(index.FindForOwner("zzz", SameOwner));
        Assert.Null(index.FindForOwner("abc", _ => "other"));
    }

    [Fact]
    public void ANoOwnerSessionIsFoundByItsSessionId()
    {
        var index = new OwnerIndex<string>();
        index.Remember("s1", "server");

        Assert.Equal("server", index.FindForOwner("s1", id => id));
    }
}
