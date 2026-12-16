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
    public void Load_shows_a_blank_prompt_when_the_file_does_not_set_one()
    {
        var draft = new GlobalSettingsForm(_path).Load();

        Assert.Equal(string.Empty, draft.ReviewPrompt);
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
}
