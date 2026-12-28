using AiDevHelpers.Helpers.ConfigHelper.Settings;
using Xunit;

namespace AiDevHelpers.Helpers.ConfigHelper.Tests;

public sealed class ReviewPromptTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "review-prompt-tests", Guid.NewGuid().ToString("N"));

    public ReviewPromptTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Write(string name, string json)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, json);
        return path;
    }

    private string Missing(string name) => Path.Combine(_root, name);

    [Fact]
    public void Default_prompt_when_neither_file_sets_it()
    {
        var resolver = new SettingsResolver(Missing("g.json"), Missing("r.json"));

        Assert.Equal(SettingsResolver.DefaultReviewPrompt, resolver.ReviewPrompt());
    }

    [Fact]
    public void Global_value_is_used_when_the_repo_has_none()
    {
        var global = Write("g1.json", "{\"review.prompt\":\"Check security.\"}");

        var resolver = new SettingsResolver(global, Missing("r1.json"));

        Assert.Equal("Check security.", resolver.ReviewPrompt());
    }

    [Fact]
    public void Repo_value_wins_over_global()
    {
        var global = Write("g2.json", "{\"review.prompt\":\"Check security.\"}");
        var repo = Write("r2.json", "{\"review.prompt\":\"Check the migrations.\"}");

        var resolver = new SettingsResolver(global, repo);

        Assert.Equal("Check the migrations.", resolver.ReviewPrompt());
    }

    [Fact]
    public void Empty_repo_value_is_ignored()
    {
        var global = Write("g3.json", "{\"review.prompt\":\"Check security.\"}");
        var repo = Write("r3.json", "{\"review.prompt\":\"\"}");

        var resolver = new SettingsResolver(global, repo);

        Assert.Equal("Check security.", resolver.ReviewPrompt());
    }

    [Fact]
    public void Review_prompt_is_a_known_key_and_loads_without_a_problem()
    {
        var global = Write("g4.json", "{\"review.prompt\":\"Check security.\"}");

        var snapshot = new SettingsResolver(global, null).Current();

        Assert.DoesNotContain(snapshot.Problems, p => p.Contains("review.prompt", StringComparison.Ordinal));
    }

    [Fact]
    public void Request_template_defaults_when_unset()
    {
        var global = Write("g5.json", "{}");

        Assert.Equal(SettingsResolver.DefaultPlanReviewRequest, new SettingsResolver(global, null).ReviewRequestTemplate());
    }

    [Fact]
    public void Request_template_global_value_is_used()
    {
        var global = Write("g6.json", "{\"review.requestTemplate\":\"{0} / {1} / {2} / {3}\"}");

        Assert.Equal("{0} / {1} / {2} / {3}", new SettingsResolver(global, null).ReviewRequestTemplate());
    }

    [Fact]
    public void Request_template_missing_a_placeholder_falls_back_to_the_default()
    {
        var global = Write("g7.json", "{\"review.requestTemplate\":\"Review {0} {1} {2}.\"}");

        Assert.Equal(SettingsResolver.DefaultPlanReviewRequest, new SettingsResolver(global, null).ReviewRequestTemplate());
    }

    [Fact]
    public void Implementation_prompts_default_when_unset()
    {
        var global = Write("i1.json", "{}");
        var resolver = new SettingsResolver(global, null);

        Assert.Equal(SettingsResolver.DefaultImplementationPrompt, resolver.ImplementationPrompt());
        Assert.Equal(SettingsResolver.DefaultImplementationReviewPrompt, resolver.ImplementationReviewPrompt());
    }

    [Fact]
    public void Implementation_prompt_global_used_when_repo_unset_and_repo_wins_when_set()
    {
        var global = Write("i2.json", "{\"plan.implementationPrompt\":\"Global convert.\",\"plan.implementationReviewPrompt\":\"Global review.\"}");
        var repo = Write("i2r.json", "{\"plan.implementationPrompt\":\"Repo convert.\",\"plan.implementationReviewPrompt\":\"Repo review.\"}");

        Assert.Equal("Global convert.", new SettingsResolver(global, Missing("i2n.json")).ImplementationPrompt());
        Assert.Equal("Repo convert.", new SettingsResolver(global, repo).ImplementationPrompt());
        Assert.Equal("Repo review.", new SettingsResolver(global, repo).ImplementationReviewPrompt());
    }

    [Fact]
    public void Whitespace_repo_prompt_falls_back_to_global()
    {
        var global = Write("i3.json", "{\"plan.implementationPrompt\":\"Global convert.\"}");
        var repo = Write("i3r.json", "{\"plan.implementationPrompt\":\"   \"}");

        Assert.Equal("Global convert.", new SettingsResolver(global, repo).ImplementationPrompt());
    }

    [Fact]
    public void Blank_global_prompt_gives_the_default()
    {
        var global = Write("i4.json", "{\"plan.implementationPrompt\":\" \"}");

        Assert.Equal(SettingsResolver.DefaultImplementationPrompt, new SettingsResolver(global, null).ImplementationPrompt());
    }

    [Fact]
    public void Each_implementation_prompt_reads_its_own_key()
    {
        var global = Write("i5.json", "{\"plan.implementationPrompt\":\"A\",\"plan.implementationReviewPrompt\":\"B\"}");

        var resolver = new SettingsResolver(global, null);

        Assert.Equal("A", resolver.ImplementationPrompt());
        Assert.Equal("B", resolver.ImplementationReviewPrompt());
    }

    [Fact]
    public void Implementation_keys_load_without_unknown_key_problems()
    {
        var global = Write("i6.json", "{\"plan.implementationPrompt\":\"A\",\"plan.implementationReviewPrompt\":\"B\",\"plan.reviewRecheckLimit\":\"5\"}");

        var snapshot = new SettingsResolver(global, null).Current();

        Assert.DoesNotContain(snapshot.Problems, p => p.Contains("plan.", StringComparison.Ordinal));
    }

    [Fact]
    public void Implementation_prompt_defaults_are_distinct_and_non_blank()
    {
        Assert.False(string.IsNullOrWhiteSpace(SettingsResolver.DefaultImplementationPrompt));
        Assert.False(string.IsNullOrWhiteSpace(SettingsResolver.DefaultImplementationReviewPrompt));
        Assert.NotEqual(SettingsResolver.DefaultImplementationPrompt, SettingsResolver.DefaultImplementationReviewPrompt);
        Assert.NotEqual(SettingsResolver.DefaultReviewPrompt, SettingsResolver.DefaultImplementationPrompt);
        Assert.NotEqual(SettingsResolver.DefaultReviewPrompt, SettingsResolver.DefaultImplementationReviewPrompt);
    }

    [Fact]
    public void Null_repo_path_returns_the_global_value()
    {
        var global = Write("i7.json", "{\"plan.implementationPrompt\":\"A\"}");

        Assert.Equal("A", new SettingsResolver(global, null).ImplementationPrompt());
    }

    [Theory]
    [InlineData("7", 7)]
    [InlineData(" 5 ", 5)]
    [InlineData("1", 1)]
    [InlineData("10", 10)]
    public void Recheck_limit_reads_a_valid_global_value(string stored, int expected)
    {
        var global = Write("l" + expected + ".json", "{\"plan.reviewRecheckLimit\":\"" + stored + "\"}");

        Assert.Equal(expected, new SettingsResolver(global, null).ReviewRecheckLimit());
    }

    [Theory]
    [InlineData("4")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("+5")]
    [InlineData("-1")]
    [InlineData("5.0")]
    [InlineData("")]
    public void Recheck_limit_gives_4_for_an_invalid_global_value(string stored)
    {
        var global = Write("lg" + Guid.NewGuid().ToString("N") + ".json", "{\"plan.reviewRecheckLimit\":\"" + stored + "\"}");

        Assert.Equal(4, new SettingsResolver(global, null).ReviewRecheckLimit());
    }

    [Fact]
    public void Recheck_limit_repo_value_wins_over_global()
    {
        var global = Write("lr1.json", "{\"plan.reviewRecheckLimit\":\"7\"}");
        var repo = Write("lr1r.json", "{\"plan.reviewRecheckLimit\":\"2\"}");

        Assert.Equal(2, new SettingsResolver(global, repo).ReviewRecheckLimit());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("abc")]
    [InlineData("+5")]
    [InlineData("-1")]
    [InlineData("5.0")]
    [InlineData("   ")]
    public void Invalid_repo_limit_falls_back_to_global_7(string stored)
    {
        var global = Write("lr2" + Guid.NewGuid().ToString("N") + ".json", "{\"plan.reviewRecheckLimit\":\"7\"}");
        var repo = Write("lr2r" + Guid.NewGuid().ToString("N") + ".json", "{\"plan.reviewRecheckLimit\":\"" + stored + "\"}");

        Assert.Equal(7, new SettingsResolver(global, repo).ReviewRecheckLimit());
    }

    [Fact]
    public void Repo_limit_4_wins_over_global_7()
    {
        var global = Write("lr3.json", "{\"plan.reviewRecheckLimit\":\"7\"}");
        var repo = Write("lr3r.json", "{\"plan.reviewRecheckLimit\":\"4\"}");

        Assert.Equal(4, new SettingsResolver(global, repo).ReviewRecheckLimit());
    }

    [Fact]
    public void Json_number_limit_is_ignored()
    {
        var global = Write("ln1.json", "{\"plan.reviewRecheckLimit\":6}");
        var repo = Write("ln1r.json", "{\"plan.reviewRecheckLimit\":6}");

        Assert.Equal(4, new SettingsResolver(global, null).ReviewRecheckLimit());
        Assert.Equal(7, new SettingsResolver(Write("ln2.json", "{\"plan.reviewRecheckLimit\":\"7\"}"), repo).ReviewRecheckLimit());
    }

    [Fact]
    public void Recheck_limit_is_a_known_key_and_loads_without_a_problem()
    {
        var global = Write("lk.json", "{\"plan.reviewRecheckLimit\":\"5\"}");

        var snapshot = new SettingsResolver(global, null).Current();

        Assert.DoesNotContain(snapshot.Problems, p => p.Contains("plan.reviewRecheckLimit", StringComparison.Ordinal));
    }

    [Fact]
    public void Plan_rechecks_min_max_and_default()
    {
        Assert.Equal(1, PlanRechecks.Min);
        Assert.Equal(10, PlanRechecks.Max);
        Assert.Equal(4, PlanRechecks.Default);
        Assert.Null(PlanRechecks.TryParse("0"));
        Assert.Equal(10, PlanRechecks.TryParse("10"));
    }

    [Fact]
    public void Planner_default_implementation_prompt_has_the_unit_format_and_a_step_line()
    {
        Assert.Contains("## Units", SettingsResolver.DefaultImplementationPrompt, StringComparison.Ordinal);
        Assert.Contains("### Unit 1: ", SettingsResolver.DefaultImplementationPrompt, StringComparison.Ordinal);
        Assert.Contains("Status: pending", SettingsResolver.DefaultImplementationPrompt, StringComparison.Ordinal);
        Assert.Contains("- [ ] ", SettingsResolver.DefaultImplementationPrompt, StringComparison.Ordinal);
    }
}

