using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Microsoft.CodeAnalysis;
using Xunit;

namespace AiDevHelpers.Helpers.RoslynHelper.Tests;

// Runs the shared findSymbol fixtures (conformance/findSymbol/cases.json) through the Roslyn helper's dispatcher. The VS
// bridge runs the same cases through its own dispatch; both must return the same reply.
public class FindSymbolFixtureTests
{
    public static IEnumerable<object[]> Cases()
    {
        var root = FixtureRoot();
        var document = JObject.Parse(File.ReadAllText(Path.Combine(root, "cases.json")));
        foreach (var testCase in (JArray)document["cases"]!)
        {
            yield return new object[] { testCase };
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task findSymbol_matches_the_shared_fixture(JToken testCase)
    {
        using var fixture = FixtureCopy.Create();
        var source = File.ReadAllBytes(Path.Combine(FixtureRoot(), "src", "Sample.cs"));
        var file = Path.Combine(fixture.Root, "Good", "Class1.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, source);

        var loaded = await new SolutionLoader().LoadAsync(fixture.SolutionPath);
        Solution? current = loaded.Solution;
        var dispatcher = new ActionDispatcher();
        FindSymbolActions.Register(dispatcher, () => current);

        var request = testCase["request"]!;
        var args = new JObject { ["file"] = file, ["name"] = request.Value<string>("name") };
        if (request["line"] is not null) args["line"] = request["line"];
        if (request["column"] is not null) args["column"] = request["column"];

        var reply = JToken.FromObject(await dispatcher.InvokeAsync("findSymbol", args));

        var expect = testCase["expect"]!;
        Assert.Equal(expect.Value<string>("status"), reply.Value<string>("status"));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant(), reply.Value<string>("hash"));

        var wanted = (JArray)expect["declarations"]!;
        var got = (JArray)reply["declarations"]!;
        Assert.Equal(wanted.Count, got.Count);
        for (var i = 0; i < wanted.Count; i++)
        {
            Assert.Equal(wanted[i].Value<string>("kind"), got[i].Value<string>("kind"));
            Assert.Equal(wanted[i].Value<string>("containingType"), got[i].Value<string>("containingType"));
            Assert.Equal(wanted[i].Value<int>("line"), got[i].Value<int>("line"));
            Assert.Equal(wanted[i].Value<int>("column"), got[i].Value<int>("column"));
        }
    }

    private static string FixtureRoot()
    {
        for (var dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            var candidate = Path.Combine(dir, "conformance", "findSymbol");
            if (File.Exists(Path.Combine(candidate, "cases.json")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("conformance/findSymbol/cases.json not found above the test output folder.");
    }
}
