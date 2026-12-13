using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Microsoft.CodeAnalysis;
using Xunit;

namespace AiDevHelpers.Helpers.RoslynHelper.Tests;

// Group A: editMethod, editMember, addMember. Same plan, refuse and apply behaviour through the helper's dispatcher.
public class GroupAActionTests
{
    private const string Source = """
        namespace Good;

        public class Widget
        {
            public string Name => "good";

            public string Describe()
            {
                return "good";
            }
        }
        """;

    private static async Task<(ActionDispatcher Dispatcher, Func<Solution?> Current, string File)> Setup(FixtureCopy fixture)
    {
        var file = Path.Combine(fixture.Root, "Good", "Class1.cs");
        File.WriteAllText(file, Source);
        var loaded = await new SolutionLoader().LoadAsync(fixture.SolutionPath);
        Solution? current = loaded.Solution;
        var dispatcher = new ActionDispatcher();
        PlanActions.Register(dispatcher, () => current, s => current = s);
        return (dispatcher, () => current, file);
    }

    private static JToken Args(string json) => JToken.Parse(json);

    private static JToken Json(object reply) => JToken.FromObject(reply);

    private static string Quote(string value) => JsonConvert.SerializeObject(value);

    private const string NewMethod = "public string Describe() { return \"changed\"; }";

    [Fact]
    public async Task edit_method_without_confirm_returns_the_plan_and_writes_nothing()
    {
        using var fixture = FixtureCopy.Create();
        var (dispatcher, _, file) = await Setup(fixture);

        var reply = Json(await dispatcher.InvokeAsync("editMethod", Args(
            $$"""{"file":{{Quote(file)}},"line":9,"column":5,"newMethodText":{{Quote(NewMethod)}}}""")));

        Assert.True((bool)reply["planned"]!, reply.ToString());
        Assert.False((bool)reply["applied"]!);
        Assert.NotEqual(JTokenType.Null, reply["check"]!["plan_hash"]!.Type);
        Assert.Equal(Source, File.ReadAllText(file));
    }

    [Fact]
    public async Task edit_method_confirmed_with_the_shown_hash_writes_to_disk()
    {
        using var fixture = FixtureCopy.Create();
        var (dispatcher, current, file) = await Setup(fixture);
        var shown = Json(await dispatcher.InvokeAsync("editMethod", Args(
            $$"""{"file":{{Quote(file)}},"line":9,"column":5,"newMethodText":{{Quote(NewMethod)}}}""")));
        var hash = (string?)shown["check"]!["plan_hash"];

        var reply = Json(await dispatcher.InvokeAsync("editMethod", Args(
            $$"""{"file":{{Quote(file)}},"line":9,"column":5,"newMethodText":{{Quote(NewMethod)}},"confirm":true,"planHash":{{Quote(hash!)}}}""")));

        Assert.True((bool)reply["applied"]!, reply.ToString());
        Assert.Contains("\"changed\"", File.ReadAllText(file));
        var documentId = current()!.GetDocumentIdsWithFilePath(file).Single();
        var cached = await current()!.GetDocument(documentId)!.GetTextAsync();
        Assert.Contains("\"changed\"", cached.ToString());
    }

    [Fact]
    public async Task edit_method_with_a_stale_hash_is_refused_and_writes_nothing()
    {
        using var fixture = FixtureCopy.Create();
        var (dispatcher, _, file) = await Setup(fixture);

        var reply = Json(await dispatcher.InvokeAsync("editMethod", Args(
            $$"""{"file":{{Quote(file)}},"line":9,"column":5,"newMethodText":{{Quote(NewMethod)}},"confirm":true,"planHash":"stale"}""")));

        Assert.False((bool)reply["applied"]!);
        Assert.False((bool)reply["planned"]!);
        Assert.Equal(Source, File.ReadAllText(file));
    }

    [Fact]
    public async Task add_member_without_confirm_returns_the_plan_and_writes_nothing()
    {
        using var fixture = FixtureCopy.Create();
        var (dispatcher, _, file) = await Setup(fixture);

        var reply = Json(await dispatcher.InvokeAsync("addMember", Args(
            $$"""{"file":{{Quote(file)}},"line":3,"members":[{"name":"Count","type":"int","accessibility":"public"}]}""")));

        Assert.True((bool)reply["planned"]!, reply.ToString());
        Assert.False((bool)reply["applied"]!);
        Assert.Equal(Source, File.ReadAllText(file));
    }

    [Fact]
    public async Task edit_member_without_confirm_returns_the_plan_and_writes_nothing()
    {
        using var fixture = FixtureCopy.Create();
        var (dispatcher, _, file) = await Setup(fixture);

        var reply = Json(await dispatcher.InvokeAsync("editMember", Args(
            $$"""{"file":{{Quote(file)}},"line":5,"newSummary":"Gives the name."}""")));

        Assert.True((bool)reply["planned"]!, reply.ToString());
        Assert.False((bool)reply["applied"]!);
        Assert.Equal(Source, File.ReadAllText(file));
    }
}
