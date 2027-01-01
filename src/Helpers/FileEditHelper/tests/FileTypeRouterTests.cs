using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

/// <summary>A fake helper that claims every apply on its extension and writes "CLAIMED" as the new text.</summary>
internal sealed class FakeTextHelper(params string[] extensions) : IFileTypeHelper
{
    public int PlanCalls { get; private set; }

    public IReadOnlyCollection<string> Extensions { get; } = extensions;

    public bool CanHandle(EditOperation op) => op is ReplaceOperation;

    public Task<FilePlan> PlanAsync(EditOperation op, string fullPath, string content, CancellationToken ct)
    {
        PlanCalls++;
        return Task.FromResult(new FilePlan("CLAIMED", 1, null));
    }
}

public sealed class FileTypeRouterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fe-route-" + Guid.NewGuid().ToString("N"));

    public FileTypeRouterTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "a.txt"), "one two");
        File.WriteAllText(Path.Combine(_root, "notes.md"), "one two");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private string Read(string name) => File.ReadAllText(Path.Combine(_root, name));

    [Fact]
    public void Duplicate_extension_registration_throws()
    {
        var router = new FileTypeRouter();
        router.Register(new FakeTextHelper(".md"));

        Assert.Throws<InvalidOperationException>(() => router.Register(new FakeTextHelper(".MD")));
    }

    [Fact]
    public void A_dotnet_extension_cannot_be_registered()
    {
        var router = new FileTypeRouter();

        Assert.Throws<InvalidOperationException>(() => router.Register(new FakeTextHelper(".cs")));
    }

    [Fact]
    public async Task A_claiming_helper_plans_the_edit_and_the_engine_writes_it_with_a_backup()
    {
        var helper = new FakeTextHelper(".md");
        var types = new FileTypeRouter();
        types.Register(helper);
        var svc = new FileEditService(new FileEditEngine(), types: types);

        var r = await svc.ExecuteAsync(new FileEditRequest("apply", FilePath: "notes.md", OldText: "one", NewText: "1"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(1, helper.PlanCalls);
        Assert.Equal("CLAIMED", Read("notes.md"));
        Assert.NotNull(r.BackupPath);
        Assert.Equal("one two", File.ReadAllText(r.BackupPath!));
    }

    [Fact]
    public async Task A_claimed_dry_run_writes_nothing_and_makes_no_backup()
    {
        var types = new FileTypeRouter();
        types.Register(new FakeTextHelper(".md"));
        var svc = new FileEditService(new FileEditEngine(), types: types);

        var r = await svc.ExecuteAsync(new FileEditRequest("apply", FilePath: "notes.md", OldText: "one", NewText: "1", DryRun: true), _root);

        Assert.True(r.Ok, r.Error);
        Assert.True(r.DryRun);
        Assert.Null(r.BackupPath);
        Assert.Equal("one two", Read("notes.md"));
        Assert.False(Directory.Exists(Path.Combine(_root, ".aidevhelpers", "backups")));
    }

    [Fact]
    public async Task A_helper_that_does_not_claim_the_operation_falls_back_to_the_text_editor()
    {
        var helper = new FakeTextHelper(".md");
        var types = new FileTypeRouter();
        types.Register(helper);
        var svc = new FileEditService(new FileEditEngine(), types: types);

        var r = await svc.ExecuteAsync(new FileEditRequest("delete", FilePath: "notes.md", Pattern: " two"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(0, helper.PlanCalls);
        Assert.Equal("one", Read("notes.md"));
    }

    [Fact]
    public async Task A_claimed_edit_on_a_text_file_with_no_helper_uses_the_legacy_path()
    {
        var types = new FileTypeRouter();
        types.Register(new FakeTextHelper(".md"));
        var svc = new FileEditService(new FileEditEngine(), types: types);

        var r = await svc.ExecuteAsync(new FileEditRequest("apply", FilePath: "a.txt", OldText: "one", NewText: "1"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("1 two", Read("a.txt"));
    }

    [Fact]
    public async Task A_claimed_apply_on_a_missing_file_is_refused_and_the_helper_is_not_called()
    {
        var helper = new FakeTextHelper(".md");
        var types = new FileTypeRouter();
        types.Register(helper);
        var svc = new FileEditService(new FileEditEngine(), types: types);

        var r = await svc.ExecuteAsync(new FileEditRequest("apply", FilePath: "missing.md", OldText: "a", NewText: "b"), _root);

        Assert.False(r.Ok);
        Assert.Equal(0, helper.PlanCalls);
    }

    [Fact]
    public async Task A_helper_that_throws_returns_an_error_and_leaves_the_file_unchanged()
    {
        var types = new FileTypeRouter();
        types.Register(new ThrowingHelper(".md"));
        var svc = new FileEditService(new FileEditEngine(), types: types);

        var r = await svc.ExecuteAsync(new FileEditRequest("apply", FilePath: "notes.md", OldText: "one", NewText: "1"), _root);

        Assert.False(r.Ok);
        Assert.Contains("helper failed", r.Error);
        Assert.Equal("one two", Read("notes.md"));
        Assert.False(Directory.Exists(Path.Combine(_root, ".aidevhelpers", "backups")));
    }

    /// <summary>A helper that claims create on its extension and writes the caller's content, upper-cased.</summary>
    private sealed class CreatingHelper(string extension) : IFileTypeHelper
    {
        public IReadOnlyCollection<string> Extensions { get; } = [extension];

        public bool CanHandle(EditOperation op) => false;

        public Task<FilePlan> PlanAsync(EditOperation op, string fullPath, string content, CancellationToken ct) =>
            throw new NotSupportedException();

        public bool CanCreate(string filePath) => true;

        public FilePlan PlanCreate(string filePath, string content) => new(content.ToUpperInvariant(), 1, null);
    }

    [Fact]
    public async Task A_claimed_create_writes_the_helpers_planned_text()
    {
        var types = new FileTypeRouter();
        types.Register(new CreatingHelper(".md"));
        var svc = new FileEditService(new FileEditEngine(), types: types);

        var r = await svc.ExecuteAsync(new FileEditRequest("create", FilePath: "new.md", Content: "hello"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("HELLO", Read("new.md"));
    }

    [Fact]
    public async Task A_claimed_create_dry_run_writes_nothing()
    {
        var types = new FileTypeRouter();
        types.Register(new CreatingHelper(".md"));
        var svc = new FileEditService(new FileEditEngine(), types: types);

        var r = await svc.ExecuteAsync(new FileEditRequest("create", FilePath: "new.md", Content: "hello", DryRun: true), _root);

        Assert.True(r.Ok, r.Error);
        Assert.False(File.Exists(Path.Combine(_root, "new.md")));
    }

    [Fact]
    public async Task A_claimed_create_on_an_existing_file_is_refused_and_never_overwrites()
    {
        var types = new FileTypeRouter();
        types.Register(new CreatingHelper(".md"));
        var svc = new FileEditService(new FileEditEngine(), types: types);

        var r = await svc.ExecuteAsync(new FileEditRequest("create", FilePath: "notes.md", Content: "hello"), _root);

        Assert.False(r.Ok);
        Assert.Equal("one two", Read("notes.md"));
    }

    /// <summary>Claims every text operation on its extension and appends "#" to the file.</summary>
    private sealed class AllOpsHelper(string extension) : IFileTypeHelper
    {
        public int PlanCalls { get; private set; }

        public IReadOnlyCollection<string> Extensions { get; } = [extension];

        public bool CanHandle(EditOperation op) => true;

        public Task<FilePlan> PlanAsync(EditOperation op, string fullPath, string content, CancellationToken ct)
        {
            PlanCalls++;
            return Task.FromResult(new FilePlan(content + "#", 1, null));
        }
    }

    [Theory]
    [InlineData("apply")]
    [InlineData("insert")]
    [InlineData("delete")]
    [InlineData("rename")]
    public async Task Each_text_action_reaches_the_helper_exactly_once(string action)
    {
        var helper = new AllOpsHelper(".md");
        var types = new FileTypeRouter();
        types.Register(helper);
        var svc = new FileEditService(new FileEditEngine(), types: types);
        var request = action switch
        {
            "apply" => new FileEditRequest("apply", FilePath: "notes.md", OldText: "one", NewText: "1"),
            "insert" => new FileEditRequest("insert", FilePath: "notes.md", Anchor: "one", Content: "X"),
            "delete" => new FileEditRequest("delete", FilePath: "notes.md", Pattern: " two"),
            _ => new FileEditRequest("rename", FilePath: "notes.md", OldName: "one", NewName: "uno"),
        };

        var r = await svc.ExecuteAsync(request, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(1, helper.PlanCalls);
        Assert.EndsWith("#", Read("notes.md"));
    }

    [Fact]
    public async Task A_claimed_edit_outside_the_root_never_reaches_the_helper()
    {
        var parent = Path.Combine(Path.GetTempPath(), "fe-outside-" + Guid.NewGuid().ToString("N"));
        var outsideFolder = Path.Combine(parent, "elsewhere");
        Directory.CreateDirectory(outsideFolder);
        try
        {
            var outside = Path.Combine(outsideFolder, "outside.md");
            File.WriteAllText(outside, "one two");
            var helper = new AllOpsHelper(".md");
            var types = new FileTypeRouter();
            types.Register(helper);
            var svc = new FileEditService(new FileEditEngine(), types: types);

            var r = await svc.ExecuteAsync(
                new FileEditRequest("apply", FilePath: "..\\elsewhere\\outside.md", OldText: "one", NewText: "1"), _root);

            Assert.False(r.Ok);
            Assert.Equal(0, helper.PlanCalls);
            Assert.Equal("one two", File.ReadAllText(outside));
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    public async Task A_claimed_edit_keeps_the_BOM_and_CRLF_and_rollback_restores_the_exact_bytes()
    {
        byte[] original = [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("one\r\ntwo")];
        File.WriteAllBytes(Path.Combine(_root, "b.md"), original);
        var types = new FileTypeRouter();
        types.Register(new AllOpsHelper(".md"));
        var svc = new FileEditService(new FileEditEngine(), types: types);

        var edit = await svc.ExecuteAsync(new FileEditRequest("apply", FilePath: "b.md", OldText: "one", NewText: "1"), _root);
        Assert.True(edit.Ok, edit.Error);
        Assert.Equal(original, File.ReadAllBytes(edit.BackupPath!));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(Path.Combine(_root, "b.md"))[..3]);

        var back = await svc.ExecuteAsync(new FileEditRequest("rollback", BackupPath: edit.BackupPath, TargetFilePath: "b.md"), _root);

        Assert.True(back.Ok, back.Error);
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(_root, "b.md")));
    }

    [Fact]
    public void The_longest_matching_extension_wins_in_either_order()
    {
        var ts = new AllOpsHelper(".ts");
        var dts = new AllOpsHelper(".d.ts");
        var router = new FileTypeRouter();
        router.Register(dts);
        router.Register(ts);

        Assert.Same(dts, router.FindByPath("x.d.ts"));
        Assert.Same(ts, router.FindByPath("x.ts"));
    }

    [Fact]
    public void An_extension_without_a_leading_dot_is_refused()
    {
        var router = new FileTypeRouter();

        Assert.Throws<ArgumentException>(() => router.Register(new AllOpsHelper("md")));
        Assert.Throws<ArgumentException>(() => router.Register(new AllOpsHelper(".")));
    }

    [Fact]
    public void A_failed_registration_leaves_no_extension_behind()
    {
        var router = new FileTypeRouter();
        router.Register(new AllOpsHelper(".md"));

        Assert.Throws<InvalidOperationException>(() => router.Register(new TwoExtensionsHelper()));

        Assert.Null(router.FindByPath("a.txt"));
    }

    private sealed class TwoExtensionsHelper : IFileTypeHelper
    {
        public IReadOnlyCollection<string> Extensions { get; } = [".txt", ".md"];

        public bool CanHandle(EditOperation op) => true;

        public Task<FilePlan> PlanAsync(EditOperation op, string fullPath, string content, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class ThrowingHelper(string extension) : IFileTypeHelper
    {
        public IReadOnlyCollection<string> Extensions { get; } = [extension];

        public bool CanHandle(EditOperation op) => op is ReplaceOperation;

        public Task<FilePlan> PlanAsync(EditOperation op, string fullPath, string content, CancellationToken ct) =>
            throw new InvalidOperationException("boom");
    }

    [Fact]
    public async Task A_batch_goes_through_the_legacy_path_because_no_helper_claims_it()
    {
        var helper = new FakeTextHelper(".md");
        var types = new FileTypeRouter();
        types.Register(helper);
        var planner = new FileEditPlanner(new FileEditEngine(), types: types);
        var batch = new EditBatchOperation("notes.md", [new ReplaceOperation("notes.md", "one", "1")]);

        var r = await planner.ApplyAsync(batch, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(0, helper.PlanCalls);
        Assert.Equal("1 two", Read("notes.md"));
    }
}
