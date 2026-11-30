using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class LastActionResultTests
{
    private const string Json = """{"action":"install","ok":true,"message":"installed AiDevHelpers","at":"2026-11-29T10:00:00Z"}""";

    [Fact]
    public void ShowsAResultNeverShownBefore()
    {
        var line = LastActionResult.Pending(Json, null, out var at);

        Assert.NotNull(line);
        Assert.Contains("installed AiDevHelpers", line, StringComparison.Ordinal);
        Assert.Equal(DateTimeOffset.Parse("2026-11-29T10:00:00Z"), at);
    }

    [Fact]
    public void ShowsAResultNewerThanTheLastOneShown()
    {
        Assert.NotNull(LastActionResult.Pending(Json, DateTimeOffset.Parse("2026-11-29T09:00:00Z"), out _));
    }

    [Fact]
    public void IgnoresAResultAlreadyShown()
    {
        Assert.Null(LastActionResult.Pending(Json, DateTimeOffset.Parse("2026-11-29T10:00:00Z"), out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("""{"action":"install"}""")]
    public void AMissingOrMalformedFileShowsNothing(string? json)
    {
        Assert.Null(LastActionResult.Pending(json, null, out _));
    }

    [Fact]
    public void AFailureIsReportedAsNotFinished()
    {
        var failed = """{"action":"uninstall","ok":false,"message":"sc.exe delete failed with 5.","at":"2026-11-29T10:00:00Z"}""";

        var line = LastActionResult.Pending(failed, null, out _);

        Assert.Contains("did not finish", line, StringComparison.Ordinal);
        Assert.Contains("sc.exe delete failed with 5.", line, StringComparison.Ordinal);
    }

    [Fact]
    public void TakeShowsAResultOnceAndRecordsIt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "last-action-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var result = Path.Combine(dir, "last-action.json");
            var shown = Path.Combine(dir, "tray", "last-shown.txt");
            File.WriteAllText(result, Json);

            Assert.NotNull(LastActionResult.Take(result, shown));
            Assert.Null(LastActionResult.Take(result, shown));
            Assert.Null(LastActionResult.Take(Path.Combine(dir, "missing.json"), shown));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ALongMessageIsCutAndControlCharactersAreDropped()
    {
        var long_ = new string('x', 1000);
        var json = $$"""{"action":"install","ok":true,"message":"a\r\nb{{long_}}","at":"2026-11-29T10:00:00Z"}""";

        var line = LastActionResult.Pending(json, null, out _)!;

        Assert.DoesNotContain('\n', line);
        Assert.True(line.Length < 400);
    }
}
