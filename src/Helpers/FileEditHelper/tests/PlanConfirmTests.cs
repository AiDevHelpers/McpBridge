using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

/// <summary>Plan-then-confirm for FileEditHelper. Written before the implementation: every test fails until unit 3.</summary>
public sealed class PlanConfirmTests : IDisposable
{
    private readonly string _root = Path.Combine(@"F:\scratch", "fe-plan-" + Guid.NewGuid().ToString("N"));
    private readonly FileEditPlanner _planner = new(new FileEditEngine());

    public PlanConfirmTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "a.txt"), "one two");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private string File_ => Path.Combine(_root, "a.txt");

    private string Text => File.ReadAllText(File_);

    private ReplaceOperation Replace(string oldText = "one", string newText = "1") =>
        new("a.txt", oldText, newText);

    [Fact]
    public async Task A_plan_returns_a_token_and_writes_nothing()
    {
        var plan = await _planner.PlanAsync(Replace(), _root);

        Assert.NotNull(plan);
        Assert.False(string.IsNullOrWhiteSpace(plan!.Token));
        Assert.Equal("one two", Text);
    }

    [Fact]
    public async Task A_confirm_with_the_token_applies_the_planned_edit()
    {
        var plan = await _planner.PlanAsync(Replace(), _root);

        var r = await _planner.ConfirmAsync(plan!.Token, _root);

        Assert.True(r.Ok);
        Assert.Equal("1 two", Text);
    }

    [Fact]
    public async Task A_failed_plan_returns_no_token()
    {
        var plan = await _planner.PlanAsync(Replace(oldText: "missing"), _root);

        Assert.Null(plan);
        Assert.Equal("one two", Text);
    }

    [Fact]
    public async Task A_confirm_is_refused_when_the_file_changed_after_the_plan()
    {
        var plan = await _planner.PlanAsync(Replace(), _root);
        File.WriteAllText(File_, "two two");

        var r = await _planner.ConfirmAsync(plan!.Token, _root);

        Assert.False(r.Ok);
        Assert.Contains("changed", r.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("two two", Text);
    }

    [Fact]
    public async Task A_same_length_change_after_the_plan_is_still_refused()
    {
        // Same length, different bytes: a size or mtime check alone would pass this.
        File.WriteAllText(File_, "xne two");
        var plan = await _planner.PlanAsync(Replace(oldText: "xne"), _root);
        File.WriteAllText(File_, "yne two");

        var r = await _planner.ConfirmAsync(plan!.Token, _root);

        Assert.False(r.Ok);
        Assert.Equal("yne two", Text);
    }

    [Fact]
    public async Task A_CRLF_to_LF_change_after_the_plan_is_refused()
    {
        File.WriteAllText(File_, "one\r\ntwo");
        var plan = await _planner.PlanAsync(Replace(oldText: "one"), _root);
        File.WriteAllText(File_, "one\ntwo");

        var r = await _planner.ConfirmAsync(plan!.Token, _root);

        Assert.False(r.Ok);
    }

    [Fact]
    public async Task A_confirm_with_an_unknown_token_is_refused()
    {
        var r = await _planner.ConfirmAsync("not-a-real-token", _root);

        Assert.False(r.Ok);
        Assert.Equal("one two", Text);
    }

    [Fact]
    public async Task A_confirm_with_a_reused_token_is_refused()
    {
        var plan = await _planner.PlanAsync(Replace(), _root);
        Assert.True((await _planner.ConfirmAsync(plan!.Token, _root)).Ok);

        var again = await _planner.ConfirmAsync(plan.Token, _root);

        Assert.False(again.Ok);
        Assert.Equal("1 two", Text);
    }

    [Fact]
    public async Task An_insert_plan_and_confirm_applies_the_insert()
    {
        var plan = await _planner.PlanAsync(new InsertOperation("a.txt", "two", " three"), _root);

        var r = await _planner.ConfirmAsync(plan!.Token, _root);

        Assert.True(r.Ok);
        Assert.Equal("one two three", Text);
    }

    [Fact]
    public async Task A_delete_plan_and_confirm_applies_the_delete()
    {
        var plan = await _planner.PlanAsync(new DeleteOperation("a.txt", " two"), _root);

        var r = await _planner.ConfirmAsync(plan!.Token, _root);

        Assert.True(r.Ok);
        Assert.Equal("one", Text);
    }

    [Fact]
    public async Task A_rename_plan_and_confirm_applies_the_rename()
    {
        var plan = await _planner.PlanAsync(new RenameOperation("a.txt", "one", "1"), _root);

        var r = await _planner.ConfirmAsync(plan!.Token, _root);

        Assert.True(r.Ok);
        Assert.Equal("1 two", Text);
    }

    [Fact]
    public async Task A_rename_is_refused_when_the_file_changed_after_the_plan()
    {
        var plan = await _planner.PlanAsync(new RenameOperation("a.txt", "one", "1"), _root);
        File.WriteAllText(File_, "one two changed");

        var r = await _planner.ConfirmAsync(plan!.Token, _root);

        Assert.False(r.Ok);
        Assert.Equal("one two changed", Text);
    }

    [Fact]
    public async Task A_rollback_plan_restores_the_backup_written_by_an_earlier_confirm()
    {
        var first = await _planner.PlanAsync(Replace(), _root);
        var applied = await _planner.ConfirmAsync(first!.Token, _root);
        Assert.True(applied.Ok);
        Assert.Equal("1 two", Text);

        var rollback = await _planner.PlanRollbackAsync(applied.BackupPath!, "a.txt", _root);
        var r = await _planner.ConfirmAsync(rollback!.Token, _root);

        Assert.True(r.Ok);
        Assert.Equal("one two", Text);
    }

    [Fact]
    public async Task The_service_plans_an_apply_request_and_confirms_it()
    {
        var svc = new FileEditService(new FileEditEngine());
        var request = new FileEditRequest("apply", FilePath: "a.txt", OldText: "one", NewText: "1");

        var plan = await svc.PlanAsync(request, _root);
        var r = await svc.ConfirmAsync(plan!.Token, _root);

        Assert.True(r.Ok);
        Assert.Equal("1 two", Text);
    }

    [Fact]
    public async Task The_service_returns_no_plan_for_an_unknown_action()
    {
        var svc = new FileEditService(new FileEditEngine());

        var plan = await svc.PlanAsync(new FileEditRequest("bogus", FilePath: "a.txt"), _root);

        Assert.Null(plan);
    }

    [Fact]
    public async Task A_confirm_writes_a_byte_exact_backup_before_the_edit()
    {
        var plan = await _planner.PlanAsync(Replace(), _root);

        var r = await _planner.ConfirmAsync(plan!.Token, _root);

        Assert.True(r.Ok);
        Assert.NotNull(r.BackupPath);
        Assert.Equal("one two", File.ReadAllText(r.BackupPath!));
    }
}
