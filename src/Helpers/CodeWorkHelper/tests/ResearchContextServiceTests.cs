using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

public sealed class ResearchContextServiceTests : IDisposable
{
    private const string Query = "widget work";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "research-" + Guid.NewGuid().ToString("N"));

    public ResearchContextServiceTests()
    {
        _ = Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "Widget.cs"), "class Widget { }");
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    private static ResearchContextService Create(FakeCodeWorkModel model) =>
        new(model, NullLogger<ResearchContextService>.Instance);

    [Fact]
    public async Task MissingWorkspace_ReturnsEmpty()
    {
        ResearchContextService service = Create(new FakeCodeWorkModel("SCORE: 0.9\nSUMMARY: x"));

        string block = await service.BuildResearchContextAsync(Query, Path.Combine(_root, "missing"));

        Assert.Equal("", block);
    }

    [Fact]
    public async Task NoFileScoresAboveMid_ReturnsEmpty()
    {
        ResearchContextService service = Create(new FakeCodeWorkModel("SCORE: 0.1\nSUMMARY: x"));

        string block = await service.BuildResearchContextAsync(Query, _root);

        Assert.Equal("", block);
    }

    [Fact]
    public async Task HighScoringFile_AppearsInHintBlock()
    {
        ResearchContextService service = Create(new FakeCodeWorkModel("SCORE: 0.9\nSUMMARY: about widget"));

        string block = await service.BuildResearchContextAsync(Query, _root);

        Assert.Contains("Highly Relevant Files", block, StringComparison.Ordinal);
        Assert.Contains("Widget.cs", block, StringComparison.Ordinal);
        Assert.Contains("about widget", block, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmbedMode_IncludesFileContent()
    {
        ResearchContextService service = Create(new FakeCodeWorkModel("SCORE: 0.9\nSUMMARY: about widget"));
        ResearchContextFormat format = new() { WillAskForMissingContext = false };

        string block = await service.BuildResearchContextAsync(Query, _root, format);

        Assert.Contains("class Widget", block, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModelReturnsNull_ScoresZero()
    {
        ResearchContextService service = Create(new FakeCodeWorkModel((string?)null));

        string block = await service.BuildResearchContextAsync(Query, _root);

        Assert.Equal("", block);
    }
}
