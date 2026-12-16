using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

// A timer's owner is the shim's owner key when the HTTP host recorded one for the session, otherwise the session id.
public sealed class TimerOwnerTests
{
    private sealed class Owners(Dictionary<string, string> keys) : ITimerOwners
    {
        public string? OwnerOf(string sessionId) => keys.TryGetValue(sessionId, out var key) ? key : null;
    }

    [Fact]
    public void ARecordedKeyIsTheOwner()
    {
        Assert.Equal("abc", TimerOwner.Of("s1", new Owners(new() { ["s1"] = "abc" })));
    }

    [Fact]
    public void WithoutAKeyTheSessionIdIsTheOwner()
    {
        Assert.Equal("s1", TimerOwner.Of("s1", new Owners(new())));
        Assert.Equal("s1", TimerOwner.Of("s1", null));
    }

    [Fact]
    public void NoSessionIsTheStdioOwner()
    {
        Assert.Equal(string.Empty, TimerOwner.Of(null, new Owners(new() { ["s1"] = "abc" })));
    }
}
