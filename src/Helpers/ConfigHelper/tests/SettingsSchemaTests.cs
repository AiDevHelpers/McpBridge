using AiDevHelpers.Helpers.ConfigHelper.Settings;
using AiDevHelpers.Plugins;
using AiDevHelpers.Plugins.Settings;
using Xunit;

namespace AiDevHelpers.Helpers.ConfigHelper.Tests;

public sealed class SettingsSchemaTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "schema-" + Guid.NewGuid().ToString("N"));

    private string File_ => Path.Combine(_root, SettingsSchema.FileName);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void DeclarationsSurviveAWriteAndARead()
    {
        var setting = new SettingDescriptor("color", SettingKind.Dropdown, "Color", "A color.")
        {
            Choices = [new("red", "Red")],
            Actions = [new SettingAction("go", SettingActionKind.Invoke, "Go", "Goes.") { Danger = DangerLevel.High }],
        };
        var owner = new SettingsOwner(
            "acme.x", "X", "loaded", [setting],
            [new PageDescriptor("main", "Main", [new SectionDescriptor("s", "S", ["color"])])],
            [new PolicyItemDescriptor("p", "P", "A policy.", ToolMode.Request, DangerLevel.High) { Tools = ["x_do"] }]);

        SettingsSchema.Create([owner]).Write(File_);

        var read = SettingsSchema.TryRead(File_)!;
        Assert.Equal(["core", "acme.x"], read.Owners.Select(o => o.Id));
        var plugin = read.Owners[1];
        Assert.Equal(DangerLevel.High, plugin.Settings[0].Actions[0].Danger);
        Assert.Equal("color", plugin.Pages[0].Sections[0].Settings[0]);
        Assert.Equal((ToolMode.Request, "x_do"), (plugin.PolicyItems[0].DefaultMode, plugin.PolicyItems[0].Tools[0]));
        Assert.Single(Directory.GetFiles(_root));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"Version":999,"Owners":[]}""")]
    [InlineData("""{"Version":1}""")]
    public void AFileThatCannotBeTrustedToParseIsNothing(string content)
    {
        Directory.CreateDirectory(_root);
        System.IO.File.WriteAllText(File_, content);

        Assert.Null(SettingsSchema.TryRead(File_));
        Assert.Null(SettingsSchema.TryRead(Path.Combine(_root, "missing.json")));
    }
}
