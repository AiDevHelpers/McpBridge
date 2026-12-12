using AiDevHelpers.Helpers.ProjectHelper;
using Xunit;

namespace AiDevHelpers.Helpers.ProjectHelper.Tests;

public sealed class TemplateOptionsAddTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tplopt-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDotnet _dotnet = new();
    private const string Solution = "AiDevHelpers.slnx";

    public TemplateOptionsAddTests()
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

    private Task<AddPlanResult> PlanAsync(Dictionary<string, string>? options) =>
        ProjectAdder.PlanAsync(
            new AddRequest(_root, Solution, "blazor", "Web", "src/Web", "/Lib/", "C#", null, [], TemplateOptions: options),
            _dotnet.Run,
            CancellationToken.None);

    private static Dictionary<string, string> Options(params (string Name, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public async Task ValidOptionsReachDotnetNew()
    {
        var plan = await PlanAsync(Options(("interactivity", "webassembly")));
        Assert.Empty(plan.Errors);
        Assert.NotNull(plan.Token);

        var confirm = await ProjectAdder.ConfirmAsync(_root, plan.Token!, _dotnet.Run, CancellationToken.None);

        Assert.True(confirm.Ok, confirm.Error);
        var create = _dotnet.NewCalls.Single(a => a.Contains("blazor") && !a.Contains("list"));
        var at = create.ToList().IndexOf("--interactivity");
        Assert.True(at >= 0);
        Assert.Equal("WebAssembly", create[at + 1]);
    }

    [Fact]
    public async Task InvalidOptionIsRefusedAtPlanWithNoToken()
    {
        var plan = await PlanAsync(Options(("interactivity", "Hybrid")));

        Assert.Null(plan.Token);
        Assert.NotEmpty(plan.Errors);
        Assert.DoesNotContain(_dotnet.NewCalls, a => a.Contains("-n"));
    }

    [Fact]
    public async Task OptionsThatNoLongerValidateRefuseTheConfirm()
    {
        var plan = await PlanAsync(Options(("interactivity", "Server")));
        Assert.NotNull(plan.Token);

        _dotnet.HelpText = "Template options:\n  -f, --framework <net10.0>  The target framework.\n                 Type: choice\n";
        var confirm = await ProjectAdder.ConfirmAsync(_root, plan.Token!, _dotnet.Run, CancellationToken.None);

        Assert.False(confirm.Ok);
        Assert.DoesNotContain(_dotnet.NewCalls, a => a.Contains("--interactivity"));
    }
}
