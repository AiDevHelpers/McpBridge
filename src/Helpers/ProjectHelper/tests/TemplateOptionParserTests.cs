using AiDevHelpers.Helpers.ProjectHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ProjectHelper.Tests;

public sealed class TemplateOptionParserTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void ParsesChoiceOptionWithChoicesAndDefault()
    {
        var result = TemplateOptionParser.Parse(Fixture("blazor-help.txt"));

        Assert.True(result.Ok);
        var interactivity = result.Items.Single(o => o.Name == "interactivity");
        Assert.Equal(TemplateOptionKind.Choice, interactivity.Kind);
        Assert.Equal("-int", interactivity.Alias);
        Assert.Equal(new[] { "Auto", "None", "Server", "WebAssembly" }, interactivity.Choices.OrderBy(c => c, StringComparer.Ordinal));
        Assert.Equal("Server", interactivity.Default);
    }

    [Fact]
    public void ParsesBoolOptionWithDefault()
    {
        var result = TemplateOptionParser.Parse(Fixture("blazor-help.txt"));

        var allInteractive = result.Items.Single(o => o.Name == "all-interactive");
        Assert.Equal(TemplateOptionKind.Bool, allInteractive.Kind);
        Assert.Equal("false", allInteractive.Default);
        Assert.Empty(allInteractive.Choices);
    }

    [Fact]
    public void ParsesFrameworkOptionWithoutAlias()
    {
        var result = TemplateOptionParser.Parse(Fixture("blazor-help.txt"));

        var framework = result.Items.Single(o => o.Name == "framework");
        Assert.Equal("-f", framework.Alias);
        Assert.Equal(TemplateOptionKind.Choice, framework.Kind);
    }

    [Fact]
    public void MissingTemplateOptionsHeaderIsAnError()
    {
        var result = TemplateOptionParser.Parse("Usage:\n  dotnet new blazor [options]\n");

        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
    }
}
