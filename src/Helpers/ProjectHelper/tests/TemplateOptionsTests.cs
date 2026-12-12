using AiDevHelpers.Helpers.ProjectHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ProjectHelper.Tests;

public sealed class TemplateOptionsTests
{
    private static IReadOnlyList<TemplateOption> BlazorOptions()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "blazor-help.txt"));
        return TemplateOptionParser.Parse(text).Items;
    }

    private static Dictionary<string, string> Request(params (string Name, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void ChoiceValueIsCanonicalisedAndEmitted()
    {
        var result = TemplateOptions.Validate(BlazorOptions(), Request(("interactivity", "webassembly")));

        Assert.Empty(result.Errors);
        Assert.Equal(new[] { "--interactivity", "WebAssembly" }, result.Arguments);
    }

    [Fact]
    public void BoolValueIsEmittedAsTrueOrFalse()
    {
        var result = TemplateOptions.Validate(BlazorOptions(), Request(("all-interactive", "true")));

        Assert.Empty(result.Errors);
        Assert.Equal(new[] { "--all-interactive", "true" }, result.Arguments);
    }

    [Fact]
    public void NoRequestIsOkAndEmpty()
    {
        var result = TemplateOptions.Validate(BlazorOptions(), Request());

        Assert.Empty(result.Errors);
        Assert.Empty(result.Arguments);
    }

    [Fact]
    public void UnknownOptionIsRefused()
    {
        var result = TemplateOptions.Validate(BlazorOptions(), Request(("no-such-option", "x")));

        Assert.Empty(result.Arguments);
        Assert.Single(result.Errors);
    }

    [Fact]
    public void ChoiceOutsideTheListIsRefused()
    {
        var result = TemplateOptions.Validate(BlazorOptions(), Request(("interactivity", "Hybrid")));

        Assert.Empty(result.Arguments);
        Assert.Single(result.Errors);
    }

    [Fact]
    public void NonBoolValueIsRefused()
    {
        var result = TemplateOptions.Validate(BlazorOptions(), Request(("all-interactive", "yes")));

        Assert.Empty(result.Arguments);
        Assert.Single(result.Errors);
    }

    [Fact]
    public void ValueStartingWithDashIsRefused()
    {
        var result = TemplateOptions.Validate(BlazorOptions(), Request(("auth", "--evil")));

        Assert.Empty(result.Arguments);
        Assert.Single(result.Errors);
    }

    [Fact]
    public void FrameworkIsRefusedBecauseItIsAParameter()
    {
        var result = TemplateOptions.Validate(BlazorOptions(), Request(("framework", "net10.0")));

        Assert.Empty(result.Arguments);
        Assert.Single(result.Errors);
    }
}
