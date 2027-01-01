using AiDevHelpers.Helpers.FileEditHelper;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

/// <summary>PatchEngine routes through the shared planner: dry runs write nothing, and a real write re-indexes once.</summary>
public sealed class PatchRoutingTests : IDisposable
{
    private sealed class CountingReindexer : IFileReindexer
    {
        public int Calls { get; private set; }

        public Task<IndexStats> IndexFileAsync(string root, string relPath, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(new IndexStats());
        }
    }

    private sealed class NoRouteIde : IIdeEditRouter
    {
        public IdeRoute Resolve(string root) => new(IdeRouteStatus.NoInstance, null, "no IDE");
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pe-route-" + Guid.NewGuid().ToString("N"));
    private readonly CountingReindexer _index = new();

    public PatchRoutingTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "a.txt"), "one two");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private PatchEngine Engine(string backupPath = ".aidevhelpers/backups") =>
        new(Microsoft.Extensions.Options.Options.Create(new CodeWorkOptions { BackupPath = backupPath }), _index, NullLogger<PatchEngine>.Instance);

    private string Text => File.ReadAllText(Path.Combine(_root, "a.txt"));

    [Fact]
    public async Task A_dry_run_writes_nothing_makes_no_backup_and_does_not_reindex()
    {
        var r = await Engine().ApplyAsync(new ReplaceOperation { FilePath = "a.txt", OldText = "one", NewText = "1", DryRun = true }, _root);

        Assert.True(r.Success, r.Error);
        Assert.True(r.WasDryRun);
        Assert.Null(r.BackupPath);
        Assert.Equal("one two", Text);
        Assert.Equal(0, _index.Calls);
    }

    [Fact]
    public async Task A_real_apply_reindexes_once_and_keeps_a_backup()
    {
        var r = await Engine().ApplyAsync(new ReplaceOperation { FilePath = "a.txt", OldText = "one", NewText = "1" }, _root);

        Assert.True(r.Success, r.Error);
        Assert.False(r.WasDryRun);
        Assert.NotNull(r.BackupPath);
        Assert.Equal("1 two", Text);
        Assert.Equal(1, _index.Calls);
    }

    [Fact]
    public async Task A_failed_apply_writes_nothing_and_does_not_reindex()
    {
        var r = await Engine().ApplyAsync(new ReplaceOperation { FilePath = "a.txt", OldText = "missing", NewText = "x" }, _root);

        Assert.False(r.Success);
        Assert.Equal("one two", Text);
        Assert.Equal(0, _index.Calls);
    }

    [Fact]
    public async Task A_relative_backup_folder_is_used_and_rollback_restores_the_original()
    {
        var engine = Engine("custom-backups");

        var r = await engine.ApplyAsync(new ReplaceOperation { FilePath = "a.txt", OldText = "one", NewText = "1" }, _root);
        Assert.True(r.Success, r.Error);
        Assert.StartsWith(Path.Combine(_root, "custom-backups"), Path.GetFullPath(r.BackupPath!));
        Assert.Equal("one two", File.ReadAllText(r.BackupPath!));

        var restored = await engine.RollbackAsync(r.BackupPath!, "a.txt", _root);

        Assert.True(restored);
        Assert.Equal("one two", Text);
    }

    [Fact]
    public async Task A_rename_keeps_its_WholeWordOnly_flag_through_the_planner()
    {
        var r = await Engine().ApplyAsync(new RenameOperation { FilePath = "a.txt", OldName = "on", NewName = "X", WholeWordOnly = false }, _root);

        Assert.True(r.Success, r.Error);
        Assert.Equal("Xe two", Text);
    }

    [Fact]
    public async Task A_dotnet_edit_with_no_IDE_route_is_refused_and_writes_nothing()
    {
        File.WriteAllText(Path.Combine(_root, "Thing.cs"), "class Old { }");
        var engine = new PatchEngine(Microsoft.Extensions.Options.Options.Create(new CodeWorkOptions()), _index,
            NullLogger<PatchEngine>.Instance, router: new NoRouteIde());

        var r = await engine.ApplyAsync(new RenameOperation { FilePath = "Thing.cs", OldName = "Old", NewName = "New" }, _root);

        Assert.False(r.Success);
        Assert.Equal("class Old { }", File.ReadAllText(Path.Combine(_root, "Thing.cs")));
        Assert.Equal(0, _index.Calls);
    }

    private sealed class ClaimingTxt : IFileTypeHelper
    {
        public int Calls { get; private set; }

        public IReadOnlyCollection<string> Extensions { get; } = [".txt"];

        public bool CanHandle(EditOperation op) => op is AiDevHelpers.Helpers.FileEditHelper.ReplaceOperation;

        public Task<FilePlan> PlanAsync(EditOperation op, string fullPath, string content, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new FilePlan(content.Replace("one", "1", StringComparison.Ordinal), 1, null));
        }
    }

    [Fact]
    public async Task PlanAndConfirm_reaches_a_claiming_helper_and_the_plan_is_written()
    {
        var helper = new ClaimingTxt();
        var types = new FileTypeRouter();
        types.Register(helper);
        var engine = new PatchEngine(Microsoft.Extensions.Options.Options.Create(new CodeWorkOptions()), _index,
            NullLogger<PatchEngine>.Instance, types: types);

        var r = await engine.PlanAndConfirmAsync(new ReplaceOperation { FilePath = "a.txt", OldText = "one", NewText = "x" }, _root);

        Assert.True(r.Success, r.Error);
        Assert.Equal(1, helper.Calls);
        Assert.Equal("1 two", Text);
    }

    [Fact]
    public async Task The_dry_run_through_PlanAndConfirm_writes_nothing()
    {
        var r = await Engine().PlanAndConfirmAsync(new ReplaceOperation { FilePath = "a.txt", OldText = "one", NewText = "1", DryRun = true }, _root);

        Assert.True(r.Success, r.Error);
        Assert.True(r.WasDryRun);
        Assert.Equal("one two", Text);
        Assert.Equal(0, _index.Calls);
    }
}
