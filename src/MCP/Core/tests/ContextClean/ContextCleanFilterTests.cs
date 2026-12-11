using System.Text.Json;
using AiDevHelpers.MCP.Core.ContextClean;
using AiDevHelpers.MCP.Core.Instructions;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.ContextClean;

public sealed class ContextCleanFilterTests
{
    private sealed class FakeCleaner(Func<string, string[]?, CleanedPrompt> produce) : IPromptCleaner
    {
        public List<(string Prompt, string[]? History)> Calls { get; } = [];

        public Task<CleanedPrompt> CleanAsync(string prompt, string[]? history, CancellationToken ct)
        {
            Calls.Add((prompt, history));
            return Task.FromResult(produce(prompt, history));
        }
    }

    private sealed class ThrowingCleaner : IPromptCleaner
    {
        public Task<CleanedPrompt> CleanAsync(string prompt, string[]? history, CancellationToken ct) =>
            throw new InvalidOperationException("cleaner failed");
    }

    private static Dictionary<string, JsonElement> Args(string prompt, params string[] history) => new()
    {
        ["prompt"] = JsonSerializer.SerializeToElement(prompt),
        ["history"] = JsonSerializer.SerializeToElement(history),
    };

    private static string? Prompt(IDictionary<string, JsonElement> args) =>
        args.TryGetValue("prompt", out JsonElement p) ? p.GetString() : null;

    [Fact]
    public void Intercepts_only_build_adaptive_context()
    {
        Assert.True(ContextCleanFilter.ShouldIntercept("build_adaptive_context"));
        Assert.True(ContextCleanFilter.ShouldIntercept("BUILD_ADAPTIVE_CONTEXT"));
        Assert.False(ContextCleanFilter.ShouldIntercept("code_work_start"));
        Assert.False(ContextCleanFilter.ShouldIntercept(null));
    }

    [Fact(Timeout = 60000)]
    public async Task Cleaned_prompt_replaces_the_prompt_and_drops_history()
    {
        var cleaner = new FakeCleaner((_, _) => new CleanedPrompt("short", TaskType.Code));
        Dictionary<string, JsonElement> args = Args("a long prompt", "turn one", "turn two");

        bool changed = await ContextCleanFilter.ApplyAsync("build_adaptive_context", args, cleaner, _ => null, CancellationToken.None);

        Assert.True(changed);
        Assert.Equal("short", Prompt(args));
        Assert.False(args.ContainsKey("history"));
        Assert.Equal(new[] { "turn one", "turn two" }, cleaner.Calls[0].History);
    }

    [Fact(Timeout = 60000)]
    public async Task Injects_the_task_type_doc_ahead_of_the_prompt()
    {
        var cleaner = new FakeCleaner((_, _) => new CleanedPrompt("cleaned", TaskType.Debug));
        Dictionary<string, JsonElement> args = Args("raw");

        await ContextCleanFilter.ApplyAsync("build_adaptive_context", args, cleaner, t => t == TaskType.Debug ? "debug doc" : null, CancellationToken.None);

        string prompt = Prompt(args)!;
        Assert.Contains("debug doc", prompt);
        Assert.EndsWith("cleaned", prompt);
    }

    [Fact(Timeout = 60000)]
    public async Task Other_tools_are_not_touched()
    {
        var cleaner = new FakeCleaner((_, _) => new CleanedPrompt("x", null));
        Dictionary<string, JsonElement> args = Args("raw");

        bool changed = await ContextCleanFilter.ApplyAsync("code_work_start", args, cleaner, _ => null, CancellationToken.None);

        Assert.False(changed);
        Assert.Empty(cleaner.Calls);
        Assert.Equal("raw", Prompt(args));
    }

    [Fact(Timeout = 60000)]
    public async Task Missing_or_blank_prompt_passes_through()
    {
        var cleaner = new FakeCleaner((_, _) => new CleanedPrompt("x", null));
        var blank = new Dictionary<string, JsonElement> { ["prompt"] = JsonSerializer.SerializeToElement("   ") };

        Assert.False(await ContextCleanFilter.ApplyAsync("build_adaptive_context", blank, cleaner, _ => null, CancellationToken.None));
        Assert.False(await ContextCleanFilter.ApplyAsync("build_adaptive_context", new Dictionary<string, JsonElement>(), cleaner, _ => null, CancellationToken.None));
        Assert.Empty(cleaner.Calls);
    }

    [Fact(Timeout = 60000)]
    public async Task Cleaner_failure_passes_the_call_through_unchanged()
    {
        Dictionary<string, JsonElement> args = Args("raw", "turn");

        bool changed = await ContextCleanFilter.ApplyAsync("build_adaptive_context", args, new ThrowingCleaner(), _ => null, CancellationToken.None);

        Assert.False(changed);
        Assert.Equal("raw", Prompt(args));
        Assert.True(args.ContainsKey("history"));
    }

    [Fact(Timeout = 60000)]
    public async Task Unchanged_prompt_leaves_arguments_alone()
    {
        var cleaner = new FakeCleaner((p, _) => new CleanedPrompt(p, null));
        Dictionary<string, JsonElement> args = Args("same", "turn");

        Assert.False(await ContextCleanFilter.ApplyAsync("build_adaptive_context", args, cleaner, _ => null, CancellationToken.None));
        Assert.True(args.ContainsKey("history"));
    }
}
