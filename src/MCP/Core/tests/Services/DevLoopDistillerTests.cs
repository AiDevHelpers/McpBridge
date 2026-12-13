using AiDevHelpers.Helpers.ModelServerHelper;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class DevLoopDistillerTests
{
    [Fact(Timeout = 60000)]
    public async Task Returns_null_when_no_model_router_is_reachable()
    {
        // Port 1 on loopback refuses connections, so the router is unreachable and the caller falls back to raw output.
        var client = ModelServerClient.CreateDefault(new Uri("http://127.0.0.1:1"));

        var summary = await DevLoopDistiller.SummarizeAsync(client, "Summarize.", "some output", CancellationToken.None);

        Assert.Null(summary);
    }

    [Fact]
    public void Capped_leaves_short_text_alone()
    {
        Assert.Equal("short", DevLoopDistiller.Capped("short"));
    }

    [Fact]
    public void Capped_cuts_long_text_and_says_how_much_was_dropped()
    {
        var text = new string('x', DevLoopDistiller.MaxRawChars + 7);

        var capped = DevLoopDistiller.Capped(text);

        Assert.StartsWith(new string('x', DevLoopDistiller.MaxRawChars), capped);
        Assert.Contains("7", capped);
    }
}

