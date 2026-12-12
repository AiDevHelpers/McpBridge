using AiDevHelpers.Helpers.ProjectHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ProjectHelper.Tests;

public sealed class ProjectAddPlanShapeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "shape-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDotnet _dotnet = new();
    private const string Solution = "AiDevHelpers.slnx";

    public ProjectAddPlanShapeTests()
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

    [Fact]
    public void NewFieldsDefaultToNoChoiceNoWorkloadsNoToken()
    {
        var result = new AddPlanResult(null, null, null, [], [], [], []);

        Assert.False(result.NeedsUserChoice);
        Assert.Null(result.TemplateName);
        Assert.Empty(result.MissingWorkloads ?? []);
        Assert.Null(result.WorkloadToken);
    }

    [Fact]
    public async Task PlanReportsTheTemplateItWasAskedFor()
    {
        var plan = await ProjectAdder.PlanAsync(
            new AddRequest(_root, Solution, "classlib", "Lib", "src/Lib", "/Lib/", "C#", null, []),
            _dotnet.Run,
            CancellationToken.None);

        Assert.Equal("classlib", plan.TemplateName);
        Assert.False(plan.NeedsUserChoice);
    }
}
