using System.Text.Json;
using AiDevHelpers.Helpers.CodeWorkHelper;
using AiDevHelpers.MCP.Core.SimpleModelInterceptor;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.SimpleModelInterceptor;

public sealed class SimpleModelServerInterceptorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "simple-model-" + Guid.NewGuid().ToString("N"));

    public SimpleModelServerInterceptorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private sealed class ScriptedDraft(params string[] replies) : IDraftModel
    {
        private readonly Queue<string> _replies = new(replies);
        public int Calls { get; private set; }

        public Task<string> CompleteAsync(string prompt, CancellationToken ct)
        {
            Calls++;
            if (_replies.Count == 0)
            {
                throw new InvalidOperationException("no reply scripted");
            }

            return Task.FromResult(_replies.Dequeue());
        }
    }

    private static SimpleModelServerInterceptorService Build(IDraftModel draft) =>
        new(draft, new PatchEngine(Options.Create(new CodeWorkOptions()), new NoOpFileReindexer(), NullLogger<PatchEngine>.Instance),
            NullLogger<SimpleModelServerInterceptorService>.Instance);

    [Fact(Timeout = 60000)]
    public async Task A_prompt_that_is_not_a_build_request_passes_through_without_a_model_call()
    {
        var draft = new ScriptedDraft();

        SimpleModelServerInterceptionResult result = await Build(draft).TryAdviseAsync("explain this method", CancellationToken.None);

        Assert.True(result.IsPassThrough);
        Assert.Equal(0, draft.Calls);
    }

    [Fact(Timeout = 60000)]
    public async Task An_architecture_answer_defers_with_architecture_help()
    {
        var draft = new ScriptedDraft("ARCHITECTURE");

        SimpleModelServerInterceptionResult result = await Build(draft).TryAdviseAsync("create a new service for billing", CancellationToken.None);

        Assert.True(result.IsDeferred);
        Assert.True(result.NeedsArchitectureHelp);
    }

    [Fact(Timeout = 60000)]
    public async Task An_uncertain_answer_defers_without_architecture_help()
    {
        var draft = new ScriptedDraft("UNCERTAIN");

        SimpleModelServerInterceptionResult result = await Build(draft).TryAdviseAsync("add a thing", CancellationToken.None);

        Assert.True(result.IsDeferred);
        Assert.False(result.NeedsArchitectureHelp);
    }

    [Fact(Timeout = 60000)]
    public async Task A_model_failure_during_classification_defers_as_uncertain()
    {
        var draft = new ScriptedDraft();

        SimpleModelServerInterceptionResult result = await Build(draft).TryAdviseAsync("create a class", CancellationToken.None);

        Assert.True(result.IsDeferred);
        Assert.False(result.NeedsArchitectureHelp);
    }

    [Fact(Timeout = 60000)]
    public async Task Try_intercept_applies_a_draft_replace_to_the_file()
    {
        string file = Path.Combine(_root, "Hello.txt");
        File.WriteAllText(file, "old line\n");
        string patch = JsonSerializer.Serialize(new[]
        {
            new { filePath = "Hello.txt", operation = "replace", oldText = "old line", newText = "new line", description = "swap" }
        });
        var draft = new ScriptedDraft("CODE", patch);

        SimpleModelServerInterceptionResult result = await Build(draft).TryInterceptAsync("create the greeting", _root, CancellationToken.None);

        Assert.True(result.HandledBySimpleModelServer);
        Assert.Contains("new line", File.ReadAllText(file));
    }

    [Fact(Timeout = 60000)]
    public async Task Try_intercept_defers_when_the_draft_returns_no_operations()
    {
        var draft = new ScriptedDraft("CODE", "[]");

        SimpleModelServerInterceptionResult result = await Build(draft).TryInterceptAsync("create the greeting", _root, CancellationToken.None);

        Assert.True(result.IsDeferred);
    }
}

public sealed class DraftIntentTests
{
    [Theory]
    [InlineData("create a new class for parsing", true)]
    [InlineData("add an endpoint for health", true)]
    [InlineData("explain how the cache works", false)]
    [InlineData("debug the crash", false)]
    [InlineData("", false)]
    public void Build_intent_needs_a_positive_signal_and_no_negative_one(string prompt, bool expected) =>
        Assert.Equal(expected, DraftIntent.IsCodeBuildIntent(prompt));
}

public sealed class DraftGuidanceFilterTests
{
    private static Dictionary<string, JsonElement> Args(string prompt) =>
        new() { ["prompt"] = JsonSerializer.SerializeToElement(prompt) };

    [Fact(Timeout = 60000)]
    public async Task A_deferred_prompt_gets_the_guidance_prefix_and_markers()
    {
        var args = Args("design the cache");

        bool changed = await DraftGuidanceFilter.ApplyAsync(
            "build_adaptive_context",
            args,
            (_, _) => Task.FromResult(SimpleModelServerInterceptionResult.Deferred("Needs a design.", true)),
            CancellationToken.None);

        Assert.True(changed);
        Assert.Equal("Needs a design.\n\n---\n\ndesign the cache", args["prompt"].GetString());
        Assert.True(args["_needsArchitectureHelp"].GetBoolean());
    }

    [Fact(Timeout = 60000)]
    public async Task A_pass_through_leaves_the_prompt_alone()
    {
        var args = Args("explain");

        bool changed = await DraftGuidanceFilter.ApplyAsync(
            "build_adaptive_context",
            args,
            (_, _) => Task.FromResult(SimpleModelServerInterceptionResult.PassThrough),
            CancellationToken.None);

        Assert.False(changed);
        Assert.Equal("explain", args["prompt"].GetString());
    }

    [Fact]
    public void Other_tools_are_not_intercepted()
    {
        Assert.False(DraftGuidanceFilter.ShouldIntercept("get_debug_events"));
        Assert.True(DraftGuidanceFilter.ShouldIntercept("build_adaptive_context"));
    }
}
