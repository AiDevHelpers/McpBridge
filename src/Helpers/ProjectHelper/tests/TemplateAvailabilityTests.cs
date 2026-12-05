using AiDevHelpers.Helpers.ProjectHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ProjectHelper.Tests;

public sealed class TemplateAvailabilityTests
{
    private static IReadOnlyList<TemplateInfo> Listed(params string[] shortNames) =>
        shortNames.Select(s => new TemplateInfo(s, s, ["C#"], [])).ToList();

    [Fact]
    public void ListedTemplateWithoutWorkloadIsAvailable()
    {
        var result = TemplateAvailability.Evaluate(Listed("classlib"), []);

        var entry = result.Single(t => t.ShortName == "classlib");
        Assert.Equal(TemplateSourceKind.Installed, entry.Source);
        Assert.True(entry.Available);
        Assert.Empty(entry.MissingWorkloads);
    }

    [Fact]
    public void ListedTemplateWhoseWorkloadIsMissingIsUnavailable()
    {
        var result = TemplateAvailability.Evaluate(Listed("maui"), ["android"]);

        var entry = result.Single(t => t.ShortName == "maui");
        Assert.False(entry.Available);
        Assert.Equal(new[] { "maui" }, entry.MissingWorkloads);
    }

    [Fact]
    public void UnlistedTemplateWithInstalledWorkloadIsAvailable()
    {
        var result = TemplateAvailability.Evaluate([], ["android"]);

        var entry = result.Single(t => t.ShortName == "android");
        Assert.Equal(TemplateSourceKind.WorkloadProvided, entry.Source);
        Assert.True(entry.Available);
        Assert.Null(entry.Info);
    }

    [Fact]
    public void UnlistedTemplateWithMissingWorkloadIsUnavailableNotUnknown()
    {
        var result = TemplateAvailability.Evaluate([], []);

        var entry = result.Single(t => t.ShortName == "ios");
        Assert.Equal(TemplateSourceKind.WorkloadProvided, entry.Source);
        Assert.False(entry.Available);
        Assert.Equal(new[] { "ios" }, entry.MissingWorkloads);
    }

    [Fact]
    public void UnknownInstalledStateLeavesAvailabilityUnset()
    {
        var result = TemplateAvailability.Evaluate(Listed("maui"), null);

        var entry = result.Single(t => t.ShortName == "maui");
        Assert.Null(entry.Available);
    }
}
