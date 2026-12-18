using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using AiDevHelpers.MCP.Core.Tests.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>Refusal paths only: no bridge call succeeds, because no VS bookmark route exists yet.</summary>
public sealed class BookmarkToolsTests
{
    [Fact(Timeout = 60000)]
    public async Task BookmarkSet_RelativePath_IsRefused()
    {
        using var doc = JsonDocument.Parse(await new BookmarkTools(TestEdits.NoIde()).BookmarkSet("Program.cs", 3));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("full path", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact(Timeout = 60000)]
    public async Task BookmarkGet_EmptyId_IsRefused()
    {
        using var doc = JsonDocument.Parse(await new BookmarkTools(TestEdits.NoIde()).BookmarkGet(" "));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact(Timeout = 60000)]
    public async Task BookmarkRemove_EmptyId_IsRefused()
    {
        using var doc = JsonDocument.Parse(await new BookmarkTools(TestEdits.NoIde()).BookmarkRemove(""));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
    }
}
