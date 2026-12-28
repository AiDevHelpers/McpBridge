using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class ReplyPagingTests
{
    private static JsonElement Page(string json, int offset, int limit) =>
        JsonDocument.Parse(ReplyPaging.Page(json, offset, limit, "failures", "summary.failures")).RootElement.Clone();

    [Fact]
    public void ALongListIsCutToThePageAndSaysWhereToGoOn()
    {
        var reply = Page("""{"ok":true,"failures":["a","b","c"]}""", 0, 2);

        Assert.Equal(["a", "b"], reply.GetProperty("failures").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(3, reply.GetProperty("failure_count").GetInt32());
        Assert.Equal(2, reply.GetProperty("next_offset").GetInt32());
    }

    [Fact]
    public void TheLastPageHasNoNextOffset()
    {
        var reply = Page("""{"ok":true,"summary":{"failures":["a","b","c"]}}""", 2, 2);

        Assert.Equal("c", Assert.Single(reply.GetProperty("summary").GetProperty("failures").EnumerateArray()).GetString());
        Assert.False(reply.TryGetProperty("next_offset", out _));
    }

    [Theory]
    [InlineData("""{"ok":false,"error":"no"}""")]
    [InlineData("not json")]
    public void AReplyWithNoListIsLeftAlone(string json) => Assert.Equal(json, ReplyPaging.Page(json, 0, 2, "failures"));
}
