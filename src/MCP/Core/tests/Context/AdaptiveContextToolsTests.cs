using System.Text.Json;
using AiDevHelpers.MCP.Core.Context;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Context;

public sealed class AdaptiveContextToolsTests
{
    private sealed class FixedSource(bool available, params string[] lines) : IContextSegmentSource
    {
        public bool IsAvailable => available;

        public Task<IReadOnlyList<string>> PlanAsync(string prompt, int tokenBudget, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<string>>(lines);
    }

    [Fact(Timeout = 60000)]
    public async Task Unavailable_index_says_so_instead_of_planning()
    {
        var reply = await new AdaptiveContextTools(new UnavailableContextSegmentSource()).BuildAdaptiveContext("fix the bug");

        Assert.Contains("segment index", reply);
    }

    [Fact(Timeout = 60000)]
    public async Task Available_index_returns_the_planned_segments()
    {
        var reply = await new AdaptiveContextTools(new FixedSource(true, "src/**/*.cs", "docs/**/*.md")).BuildAdaptiveContext("refactor");

        Assert.Contains("src/**/*.cs", reply);
        Assert.Contains("docs/**/*.md", reply);
    }

    [Fact(Timeout = 60000)]
    public async Task Available_index_with_no_match_says_so()
    {
        var reply = await new AdaptiveContextTools(new FixedSource(true)).BuildAdaptiveContext("nothing");

        Assert.Contains("No context segments", reply);
    }
}

