using AiDevHelpers.Helpers.ConfigHelper.Settings;
using Xunit;

namespace AiDevHelpers.Helpers.ConfigHelper.Tests;

public sealed class ReviewPromptTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "review-prompt-tests", Guid.NewGuid().ToString("N"));

    public ReviewPromptTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Write(string name, string json)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, json);
        return path;
    }

    private string Missing(string name) => Path.Combine(_root, name);

    [Fact]
    public void Default_prompt_when_neither_file_sets_it()
    {
        var resolver = new SettingsResolver(Missing("g.json"), Missing("r.json"));

        Assert.Equal("Review for what we should do better, issues, etc.", resolver.ReviewPrompt());
    }

    [Fact]
    public void Global_value_is_used_when_the_repo_has_none()
    {
        var global = Write("g1.json", "{\"review.prompt\":\"Check security.\"}");

        var resolver = new SettingsResolver(global, Missing("r1.json"));

        Assert.Equal("Check security.", resolver.ReviewPrompt());
    }

    [Fact]
    public void Repo_value_wins_over_global()
    {
        var global = Write("g2.json", "{\"review.prompt\":\"Check security.\"}");
        var repo = Write("r2.json", "{\"review.prompt\":\"Check the migrations.\"}");

        var resolver = new SettingsResolver(global, repo);

        Assert.Equal("Check the migrations.", resolver.ReviewPrompt());
    }

    [Fact]
    public void Empty_repo_value_is_ignored()
    {
        var global = Write("g3.json", "{\"review.prompt\":\"Check security.\"}");
        var repo = Write("r3.json", "{\"review.prompt\":\"\"}");

        var resolver = new SettingsResolver(global, repo);

        Assert.Equal("Check security.", resolver.ReviewPrompt());
    }

    [Fact]
    public void Review_prompt_is_a_known_key_and_loads_without_a_problem()
    {
        var global = Write("g4.json", "{\"review.prompt\":\"Check security.\"}");

        var snapshot = new SettingsResolver(global, null).Current();

        Assert.DoesNotContain(snapshot.Problems, p => p.Contains("review.prompt", StringComparison.Ordinal));
    }
}