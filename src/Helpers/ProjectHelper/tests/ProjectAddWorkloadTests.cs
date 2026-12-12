using AiDevHelpers.Common;
using AiDevHelpers.Helpers.ProjectHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ProjectHelper.Tests;

public sealed class ProjectAddWorkloadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "addwl-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDotnet _dotnet = new();
    private const string Solution = "AiDevHelpers.slnx";

    public ProjectAddWorkloadTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));
        File.WriteAllText(Path.Combine(_root, ".aidevhelpers", "project-standards.json"), """
        {
          "baseFramework": "net10.0",
          "allowedPlatformSuffixes": [ "-windows" ],
          "properties": { "Nullable": "enable" },
          "analyzers": [ "Foo.Analyzers" ],
          "exceptions": []
        }
        """);
        File.WriteAllText(Path.Combine(_root, Solution),
            "<Solution>\n  <Folder Name=\"/Lib/\">\n    <Project Path=\"src/Core/Core.csproj\" />\n  </Folder>\n</Solution>\n");
        Directory.CreateDirectory(Path.Combine(_root, "src", "Core"));
        File.WriteAllText(Path.Combine(_root, "src", "Core", "Core.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n  <ItemGroup>\n    <PackageReference Include=\"Foo.Analyzers\" Version=\"1.0.0\" />\n  </ItemGroup>\n</Project>\n");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>The fixture list plus a row for androidlib, a template that needs the android workload.</summary>
    private void ListWithAndroidTemplate() =>
        _dotnet.ListText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "dotnet-new-list.txt"))
            + "\n" + "Android Class Library".PadRight(40) + "androidlib".PadRight(36) + "[C#]".PadRight(12) + "Android/Library\n";

    /// <summary>The fixture workload list without the android row, so android is missing.</summary>
    private void WithoutAndroid() =>
        _dotnet.WorkloadListText = string.Join("\n", _dotnet.WorkloadListText.Split('\n').Where(l => !l.StartsWith("android", StringComparison.Ordinal)));

    private Task<AddPlanResult> PlanAsync(string template) =>
        ProjectAdder.PlanAsync(new AddRequest(_root, Solution, template, "Lib", "src/Lib", "/Lib/", "C#", null, []), _dotnet.Run, CancellationToken.None);

    [Fact]
    public async Task ListedTemplateWithMissingWorkloadPlansWithATokenAndReportsTheWorkload()
    {
        ListWithAndroidTemplate();
        WithoutAndroid();

        var plan = await PlanAsync("androidlib");

        Assert.NotNull(plan.Token);
        Assert.Equal(new[] { "android" }, plan.MissingWorkloads);
    }

    [Fact]
    public async Task ConfirmIsRefusedWhileTheWorkloadIsMissingAndWritesNothing()
    {
        ListWithAndroidTemplate();
        WithoutAndroid();
        var plan = await PlanAsync("androidlib");

        var result = await ProjectAdder.ConfirmAsync(_root, plan.Token!, _dotnet.Run, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("android", result.Error);
        Assert.Empty(_dotnet.NewCalls);
        Assert.False(Directory.Exists(Path.Combine(_root, "src", "Lib")));
    }

    [Fact]
    public async Task ConfirmProceedsOnceTheWorkloadIsInstalled()
    {
        ListWithAndroidTemplate();
        WithoutAndroid();
        var plan = await PlanAsync("androidlib");

        // Stands in for the confirmed workload install having run.
        _dotnet.WorkloadListText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "workload-list.txt"));
        var result = await ProjectAdder.ConfirmAsync(_root, plan.Token!, _dotnet.Run, CancellationToken.None);

        Assert.True(result.Ok, result.Error);
    }

    [Fact]
    public async Task UnlistedWorkloadTemplateReportsTheMissingWorkloadWithoutAToken()
    {
        WithoutAndroid();

        var plan = await PlanAsync("androidlib");

        Assert.Null(plan.Token);
        Assert.Null(plan.ProjectPath);
        Assert.Empty(plan.Errors);
        Assert.Equal(new[] { "android" }, plan.MissingWorkloads);
        Assert.Empty(_dotnet.NewCalls);
    }
}
