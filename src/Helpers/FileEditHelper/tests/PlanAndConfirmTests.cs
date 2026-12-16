using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

/// <summary>The in-process plan-then-confirm used by tools that already hold their own confirm step.</summary>
public sealed class PlanAndConfirmTests : IDisposable
{
    private readonly string _root = Path.Combine(@"F:\scratch", "fe-pac-" + Guid.NewGuid().ToString("N"));

    public PlanAndConfirmTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "n.txt"), "one two");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public async Task PlanAndConfirm_applies_the_edit_through_a_token()
    {
        var svc = new FileEditService(new FileEditEngine());

        var r = await svc.PlanAndConfirmAsync(new FileEditRequest("apply", FilePath: "n.txt", OldText: "one", NewText: "1"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("1 two", File.ReadAllText(Path.Combine(_root, "n.txt")));
    }

    [Fact]
    public async Task PlanAndConfirm_refused_plan_writes_nothing()
    {
        var svc = new FileEditService(new FileEditEngine());

        var r = await svc.PlanAndConfirmAsync(new FileEditRequest("apply", FilePath: "n.txt", OldText: "missing", NewText: "x"), _root);

        Assert.False(r.Ok);
        Assert.Equal("one two", File.ReadAllText(Path.Combine(_root, "n.txt")));
    }
}
