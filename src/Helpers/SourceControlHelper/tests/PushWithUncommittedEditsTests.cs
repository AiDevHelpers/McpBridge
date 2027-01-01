using System.Diagnostics;
using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>A push sends commits only, so uncommitted edits do not block it: they are listed. A merge or a pull still needs a clean tree.</summary>
public sealed class PushWithUncommittedEditsTests : IClassFixture<PushWithUncommittedEditsTests.Template>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "push-dirty-" + Guid.NewGuid().ToString("N"));
    private readonly string _origin;
    private readonly string _repo;

    public PushWithUncommittedEditsTests(Template template)
    {
        _origin = Path.Combine(_root, "origin.git");
        _repo = Path.Combine(_root, "repo");
        foreach (var folder in Directory.EnumerateDirectories(template.Root, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(_root, Path.GetRelativePath(template.Root, folder)));
        }

        foreach (var file in Directory.EnumerateFiles(template.Root, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(_root, Path.GetRelativePath(template.Root, file)));
        }
    }

    /// <summary>One origin and a repo with a commit to push, made once and copied for each test. The remote is a relative path, so a copy uses its own origin.</summary>
    public sealed class Template : IDisposable
    {
        public Template()
        {
            Directory.CreateDirectory(Root);
            Git(Root, "init", "--bare", "-b", "trunk", "origin.git");
            Clone(Root, "repo");
            Commit(Path.Combine(Root, "repo"), "rules.md", "one");
            Git(Path.Combine(Root, "repo"), "push", "-u", "origin", "trunk");
            Commit(Path.Combine(Root, "repo"), "docs.md", "ready to push");
        }

        public string Root { get; } = Path.Combine(Path.GetTempPath(), "push-dirty-template-" + Guid.NewGuid().ToString("N"));

        public void Dispose() => Delete(Root);
    }

    public void Dispose() => Delete(_root);

    [Fact]
    public async Task A_push_with_uncommitted_edits_runs_and_lists_them()
    {
        File.WriteAllText(Path.Combine(_repo, "rules.md"), "someone else's edit");
        File.WriteAllText(Path.Combine(_repo, "new.md"), "not added yet");
        var service = Service();

        var planned = await service.PlanAsync(_repo, "push", pushRef: "trunk");
        var result = await service.ConfirmAsync(planned.Token);

        Assert.Equal(["rules.md", "new.md"], planned.Uncommitted);
        Assert.True(result.Ok, result.Output);
        Assert.Equal(Git(_repo, "rev-parse", "HEAD"), Git(_origin, "rev-parse", "trunk"));
        Assert.Equal("someone else's edit", File.ReadAllText(Path.Combine(_repo, "rules.md")));
    }

    [Fact]
    public async Task A_push_step_in_a_sequence_lists_uncommitted_edits()
    {
        File.WriteAllText(Path.Combine(_repo, "rules.md"), "someone else's edit");

        var planned = await Service().PlanSequenceAsync(_repo, ["push"], pushRef: "trunk");

        Assert.Equal(["rules.md"], planned.Uncommitted);
    }

    [Fact]
    public async Task A_sequence_that_commits_first_lists_nothing()
    {
        File.WriteAllText(Path.Combine(_repo, "rules.md"), "my edit");

        var planned = await Service().PlanSequenceAsync(_repo, ["stage", "commit", "push"], ["rules.md"], "Edit", pushRef: "trunk");

        Assert.Empty(planned.Uncommitted);
    }

    [Fact]
    public async Task A_push_from_a_clean_tree_lists_nothing()
    {
        Assert.Empty((await Service().PlanAsync(_repo, "push", pushRef: "trunk")).Uncommitted);
    }

    [Fact]
    public async Task A_merge_still_needs_a_clean_tree_for_the_files_it_brings_in()
    {
        Git(_repo, "checkout", "-b", "side");
        Commit(_repo, "rules.md", "side change");
        Git(_repo, "checkout", "trunk");
        File.WriteAllText(Path.Combine(_repo, "rules.md"), "someone else's edit");

        await Assert.ThrowsAsync<ArgumentException>(() => Service().PlanAsync(_repo, "merge", branch: "side"));
        await Assert.ThrowsAsync<ArgumentException>(() => Service().PlanSequenceAsync(_repo, ["merge"], branch: "side", mergeRef: "side"));
    }

    [Fact]
    public async Task A_merge_of_files_the_tree_does_not_touch_is_allowed_with_uncommitted_edits()
    {
        Git(_repo, "checkout", "-b", "side");
        Commit(_repo, "other.md", "side change");
        Git(_repo, "checkout", "trunk");
        File.WriteAllText(Path.Combine(_repo, "rules.md"), "someone else's edit");

        Assert.Contains("merge", (await Service().PlanAsync(_repo, "merge", branch: "side")).Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_push_that_must_merge_origin_first_still_needs_a_clean_tree()
    {
        var other = Path.Combine(_root, "other");
        Clone(_root, "other");
        Commit(other, "rules.md", "from another clone");
        Git(other, "push", "origin", "trunk");
        File.WriteAllText(Path.Combine(_repo, "rules.md"), "someone else's edit");

        await Assert.ThrowsAsync<ArgumentException>(() => Service().PlanAsync(_repo, "push"));
        await Assert.ThrowsAsync<ArgumentException>(() => Service().PlanSequenceAsync(_repo, ["push"]));
        Git(_repo, "checkout", "--", "rules.md");
        Assert.Contains("merge", (await Service().PlanAsync(_repo, "push")).Description, StringComparison.Ordinal);
    }

    private static SourceControlService Service() => new(new ProcessGitRunner());

    // git writes read-only object files; clear the flag so the folder can be deleted.
    private static void Delete(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(root, recursive: true);
    }

    private static void Clone(string root, string name)
    {
        var folder = Path.Combine(root, name);
        Git(root, "clone", "origin.git", name);
        File.AppendAllText(Path.Combine(folder, ".git", "config"), "[user]\n\tname = t\n\temail = t@example.test\n[core]\n\tautocrlf = false\n");
        Git(folder, "remote", "set-url", "origin", "../origin.git");
        Git(folder, "symbolic-ref", "HEAD", "refs/heads/trunk");
    }

    private static void Commit(string folder, string file, string text)
    {
        File.WriteAllText(Path.Combine(folder, file), text);
        Git(folder, "add", file);
        Git(folder, "commit", "-m", file);
    }

    private static string Git(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, string.Join(' ', arguments) + ": " + error.Result);
        return output.Trim();
    }
}
