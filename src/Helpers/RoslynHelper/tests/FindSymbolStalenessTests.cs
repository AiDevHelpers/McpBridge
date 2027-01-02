using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AiDevHelpers.Helpers.RoslynHelper.Tests;

// findSymbol compares every solution document with disk before it looks anything up. A document that changed on disk
// after the solution was loaded makes the reply "stale", so the caller never edits positions that no longer match the file.
public class FindSymbolStalenessTests
{
    private const string GoodSource = "namespace Good;\n\npublic class Widget\n{\n    public void Spin() { }\n}\n";
    private const string DependentSource = "namespace Dependent;\n\npublic class Consumer\n{\n}\n";

    private static async Task<(ActionDispatcher Dispatcher, string GoodFile, string DependentFile)> Setup(FixtureCopy fixture)
    {
        var goodFile = Path.Combine(fixture.Root, "Good", "Class1.cs");
        var dependentFile = Path.Combine(fixture.Root, "Dependent", "Class2.cs");
        File.WriteAllText(goodFile, GoodSource);
        File.WriteAllText(dependentFile, DependentSource);
        var loaded = await new SolutionLoader().LoadAsync(fixture.SolutionPath);
        Solution? current = loaded.Solution;
        var dispatcher = new ActionDispatcher();
        FindSymbolActions.Register(dispatcher, () => current);
        return (dispatcher, goodFile, dependentFile);
    }

    private static JToken Args(string file) => new JObject { ["file"] = file, ["name"] = "Spin" };

    [Fact]
    public async Task A_lookup_is_stale_when_the_looked_up_file_changed_on_disk_after_load()
    {
        using var fixture = FixtureCopy.Create();
        var (dispatcher, goodFile, _) = await Setup(fixture);
        File.WriteAllText(goodFile, GoodSource + "// edited on disk\n");

        var reply = JToken.FromObject(await dispatcher.InvokeAsync("findSymbol", Args(goodFile)));

        Assert.Equal("stale", reply.Value<string>("status"));
    }

    [Fact]
    public async Task A_lookup_is_stale_when_another_document_of_the_solution_changed_on_disk()
    {
        using var fixture = FixtureCopy.Create();
        var (dispatcher, goodFile, dependentFile) = await Setup(fixture);
        File.WriteAllText(dependentFile, DependentSource + "// edited on disk\n");

        var reply = JToken.FromObject(await dispatcher.InvokeAsync("findSymbol", Args(goodFile)));

        Assert.Equal("stale", reply.Value<string>("status"));
    }

    [Fact]
    public async Task A_lookup_is_found_when_nothing_changed_on_disk()
    {
        using var fixture = FixtureCopy.Create();
        var (dispatcher, goodFile, _) = await Setup(fixture);

        var reply = JToken.FromObject(await dispatcher.InvokeAsync("findSymbol", Args(goodFile)));

        Assert.Equal("found", reply.Value<string>("status"));
    }
}
