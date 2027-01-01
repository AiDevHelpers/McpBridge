using AiDevHelpers.Helpers.CodeWorkHelper;
using AiDevHelpers.Helpers.FileEditHelper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

/// <summary>The file-type router is one DI singleton, so file_edit and PatchEngine both route through the same helper.</summary>
public sealed class FileTypeRoutingDiTests : IDisposable
{
    private sealed class ClaimingMd : IFileTypeHelper
    {
        public int Calls { get; private set; }

        public IReadOnlyCollection<string> Extensions { get; } = [".md"];

        public bool CanHandle(EditOperation op) => op is AiDevHelpers.Helpers.FileEditHelper.ReplaceOperation;

        public Task<FilePlan> PlanAsync(EditOperation op, string fullPath, string content, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new FilePlan(content.Replace("one", "1", StringComparison.Ordinal), 1, null));
        }
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "fe-di-" + Guid.NewGuid().ToString("N"));

    public FileTypeRoutingDiTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "notes.md"), "one two");
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Fact(Timeout = 60000)]
    public async Task FileEditService_and_PatchEngine_resolved_from_DI_both_route_through_the_same_helper()
    {
        var services = new ServiceCollection();
        _ = services.AddLogging();
        _ = services.AddAiDevHelpersMcp(new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();

        var helper = new ClaimingMd();
        provider.GetRequiredService<FileTypeRouter>().Register(helper);

        var edit = await provider.GetRequiredService<FileEditService>().ExecuteAsync(
            new FileEditRequest("apply", FilePath: "notes.md", OldText: "two", NewText: "2"), _root);
        Assert.True(edit.Ok, edit.Error);
        Assert.Equal(1, helper.Calls);
        Assert.Equal("1 two", File.ReadAllText(Path.Combine(_root, "notes.md")));

        var patch = await provider.GetRequiredService<PatchEngine>().ApplyAsync(
            new AiDevHelpers.Helpers.CodeWorkHelper.ReplaceOperation { FilePath = "notes.md", OldText = "two", NewText = "3" }, _root);
        Assert.True(patch.Success, patch.Error);
        Assert.Equal(2, helper.Calls);
    }
}
