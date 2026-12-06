using AiDevHelpers.Helpers.ProjectHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ProjectHelper.Tests;

public sealed class TemplateSourceTests
{
    private static IReadOnlyList<TemplateInfo> Listed()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "dotnet-new-list.txt"));
        return TemplateList.Parse(text).Items;
    }

    [Fact]
    public void ListedTemplateIsInstalled()
    {
        var result = TemplateSource.Resolve("classlib", Listed());

        Assert.Equal(TemplateSourceKind.Installed, result.Kind);
        Assert.Empty(result.Workloads);
    }

    [Fact]
    public void AbsentTemplateWithAWorkloadIsWorkloadProvided()
    {
        // maui is not in the fixture list; its workload is what would provide it.
        var result = TemplateSource.Resolve("maui", Listed());

        Assert.Equal(TemplateSourceKind.WorkloadProvided, result.Kind);
        Assert.Equal(new[] { "maui" }, result.Workloads);
    }

    [Fact]
    public void AbsentTemplateWithNoWorkloadIsUnknown()
    {
        var result = TemplateSource.Resolve("no-such-template", Listed());

        Assert.Equal(TemplateSourceKind.Unknown, result.Kind);
        Assert.Empty(result.Workloads);
    }

    [Fact]
    public void LookupIgnoresCase()
    {
        var result = TemplateSource.Resolve("CLASSLIB", Listed());

        Assert.Equal(TemplateSourceKind.Installed, result.Kind);
    }
}
