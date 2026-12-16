using System.Text;
using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

/// <summary>Multi-edit batches: applied in order, written once, newlines follow the file, and planned like any other edit.</summary>
public sealed class BatchEditTests : IDisposable
{
    private readonly string _root = Path.Combine(@"F:\scratch", "fe-batch-" + Guid.NewGuid().ToString("N"));

    public BatchEditTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private string P(string name) => Path.Combine(_root, name);

    private sealed class OpenRouter : IIdeEditRouter
    {
        public IdeRoute Resolve(string root) => new(IdeRouteStatus.Ok, @"F:\x\app.sln", null);
    }

    private sealed class RecordingApplier : IIdeEditApplier
    {
        public EditOperation? Seen { get; private set; }

        public Task<string?> LaunchAsync(string solutionPath, CancellationToken ct) => Task.FromResult<string?>(null);

        public Task<EditResult> ApplyAsync(EditOperation op, string root, string solutionPath, CancellationToken ct)
        {
            Seen = op;
            return Task.FromResult(new EditResult(true, null, op.FilePath, 2));
        }
    }

    [Fact]
    public async Task A_batch_applies_every_edit_in_order()
    {
        File.WriteAllText(P("a.txt"), "one two three");
        var batch = new EditBatchOperation("a.txt", [new ReplaceOperation("a.txt", "one", "1"), new ReplaceOperation("a.txt", "three", "3")]);

        var r = await new FileEditEngine().ApplyAsync(batch, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("1 two 3", File.ReadAllText(P("a.txt")));
    }

    [Fact]
    public async Task A_batch_with_one_failing_edit_writes_nothing()
    {
        File.WriteAllText(P("b.txt"), "one two");
        var batch = new EditBatchOperation("b.txt", [new ReplaceOperation("b.txt", "one", "1"), new ReplaceOperation("b.txt", "missing", "x")]);

        var r = await new FileEditEngine().ApplyAsync(batch, _root);

        Assert.False(r.Ok);
        Assert.Equal("one two", File.ReadAllText(P("b.txt")));
    }

    [Fact]
    public async Task A_batch_on_a_CRLF_file_writes_CRLF_newlines_only()
    {
        File.WriteAllBytes(P("c.txt"), Encoding.UTF8.GetBytes("alpha\r\nbeta\r\n"));
        var batch = new EditBatchOperation("c.txt", [new InsertOperation("c.txt", "alpha", "\nmid", true)]);

        var r = await new FileEditEngine().ApplyAsync(batch, _root);

        Assert.True(r.Ok, r.Error);
        var text = File.ReadAllText(P("c.txt"));
        Assert.Equal("alpha\r\nmid\r\nbeta\r\n", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_batch_is_planned_and_confirmed_as_one_write()
    {
        File.WriteAllText(P("d.txt"), "x y");
        var planner = new FileEditPlanner(new FileEditEngine());
        var plan = await planner.PlanAsync(new EditBatchOperation("d.txt", [new ReplaceOperation("d.txt", "x", "X"), new ReplaceOperation("d.txt", "y", "Y")]), _root);

        Assert.NotNull(plan);
        Assert.Equal("x y", File.ReadAllText(P("d.txt")));

        var r = await planner.ConfirmAsync(plan!.Token, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("X Y", File.ReadAllText(P("d.txt")));
    }

    [Fact]
    public async Task A_batch_on_a_dotnet_file_goes_to_the_IDE_as_one_batch()
    {
        File.WriteAllText(P("Program.cs"), "class A { }");
        var applier = new RecordingApplier();
        var planner = new FileEditPlanner(new FileEditEngine(), router: new OpenRouter(), applier: applier);
        var plan = await planner.PlanAsync(new EditBatchOperation("Program.cs", [new ReplaceOperation("Program.cs", "class", "record"), new ReplaceOperation("Program.cs", "A", "B")]), _root);

        Assert.NotNull(plan);

        var r = await planner.ConfirmAsync(plan!.Token, _root);

        Assert.True(r.Ok, r.Error);
        Assert.IsType<EditBatchOperation>(applier.Seen);
        Assert.Equal("class A { }", File.ReadAllText(P("Program.cs")));
    }
}
