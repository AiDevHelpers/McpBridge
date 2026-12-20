using System.Text.Json.Nodes;
using AiDevHelpers.Helpers.ConfigHelper.Settings;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class ReviewPromptFormTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "review-prompt-form-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public ReviewPromptFormTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "config.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Load_shows_the_default_prompt_when_the_file_does_not_set_one()
    {
        var draft = new GlobalSettingsForm(_path).Load();

        Assert.Equal(SettingsResolver.DefaultReviewPrompt, draft.ReviewPrompt);
    }

    [Fact]
    public void Load_shows_the_global_prompt()
    {
        File.WriteAllText(_path, "{\"review.prompt\":\"Check security.\"}");

        var draft = new GlobalSettingsForm(_path).Load();

        Assert.Equal("Check security.", draft.ReviewPrompt);
    }

    [Fact]
    public void Save_writes_the_trimmed_prompt()
    {
        var form = new GlobalSettingsForm(_path);
        var draft = form.Load() with { ReviewPrompt = "  Check the migrations.  " };

        form.Save(draft);

        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.Equal("Check the migrations.", saved[SettingKeys.ReviewPrompt]!.GetValue<string>());
    }

    [Fact]
    public void Save_with_a_blank_prompt_removes_the_key()
    {
        File.WriteAllText(_path, "{\"review.prompt\":\"Check security.\"}");
        var form = new GlobalSettingsForm(_path);
        var draft = form.Load() with { ReviewPrompt = "   " };

        form.Save(draft);

        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.False(saved.ContainsKey(SettingKeys.ReviewPrompt));
    }

    [Fact]
    public void Save_of_the_unchanged_default_prompt_removes_the_key()
    {
        var form = new GlobalSettingsForm(_path);
        var draft = form.Load() with { ReviewPrompt = SettingsResolver.DefaultReviewPrompt };

        form.Save(draft);

        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.False(saved.ContainsKey(SettingKeys.ReviewPrompt));
    }

    [Fact]
    public void Load_shows_the_default_request_template_when_the_file_does_not_set_one()
    {
        var draft = new GlobalSettingsForm(_path).Load();

        Assert.Equal(SettingsResolver.DefaultPlanReviewRequest, draft.RequestTemplate);
    }

    [Fact]
    public void Save_refuses_a_request_template_missing_a_placeholder()
    {
        var form = new GlobalSettingsForm(_path);
        var draft = form.Load() with { RequestTemplate = "Review {0} {1} {2}." };

        Assert.Throws<ArgumentException>(() => form.Save(draft));
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Save_writes_a_request_template_with_every_placeholder()
    {
        var form = new GlobalSettingsForm(_path);
        var draft = form.Load() with { RequestTemplate = "  {0} Unit {1} ({2}): {3}  " };

        form.Save(draft);

        var saved = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
        Assert.Equal("{0} Unit {1} ({2}): {3}", saved[SettingKeys.ReviewRequestTemplate]!.GetValue<string>());
    }
}
