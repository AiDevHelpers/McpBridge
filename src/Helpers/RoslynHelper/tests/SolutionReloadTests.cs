using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AiDevHelpers.Helpers.RoslynHelper.Tests;

// A change to a project file, Directory.Build.props/targets or the solution reloads the project model, so a lookup reflects
// the new project instead of the cached one.
public class SolutionReloadTests
{
    private const string GoodSource = "namespace Good;\n\npublic class Widget\n{\n    public void Spin() { }\n}\n";

    [Fact]
    public async Task A_project_file_change_reloads_the_solution_and_the_lookup_reflects_it()
    {
        using var fixture = FixtureCopy.Create();
        var goodFile = Path.Combine(fixture.Root, "Good", "Class1.cs");
        File.WriteAllText(goodFile, GoodSource);
        var loader = new SolutionLoader();
        Solution? current = (await loader.LoadAsync(fixture.SolutionPath)).Solution;
        var dispatcher = new ActionDispatcher();
        FindSymbolActions.Register(dispatcher, () => current);
        var args = new JObject { ["file"] = goodFile, ["name"] = "Spin" };

        var before = JToken.FromObject(await dispatcher.InvokeAsync("findSymbol", args));
        Assert.Equal("found", before.Value<string>("status"));

        // Excluding the default compile items drops Class1.cs from the project.
        var project = Path.Combine(fixture.Root, "Good", "Good.csproj");
        File.WriteAllText(project, File.ReadAllText(project).Replace(
            "<Nullable>enable</Nullable>", "<Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems>"));

        current = (await loader.LoadAsync(fixture.SolutionPath)).Solution;
        var after = JToken.FromObject(await dispatcher.InvokeAsync("findSymbol", args));

        Assert.Equal("fileNotInSolution", after.Value<string>("status"));
    }
}
