using System.Diagnostics;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class GitChangedFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-changed-files-tests", Guid.NewGuid().ToString("N"));

    public GitChangedFilesTests()
    {
        Directory.CreateDirectory(_root);
        Git("init", "-q");
        Git("config", "user.email", "test@example.test");
        Git("config", "user.name", "Test");
        File.WriteAllText(Path.Combine(_root, "a.txt"), "one");
        File.WriteAllText(Path.Combine(_root, "gone.txt"), "two");
        Git("add", ".");
        Git("commit", "-q", "-m", "start");
    }

    public void Dispose()
    {
        foreach (var folder in new[] { _root, _root + "-source" }.Where(Directory.Exists))
        {
            // Git marks its object files read-only on Windows; clear that before deleting.
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(folder, recursive: true);
        }
    }

    private void Git(params string[] args) => GitIn(_root, args);

    private static void GitIn(string folder, params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = folder, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    /// <summary>A second repo added as the submodule "sub" and committed in the superproject.</summary>
    private string AddSubmodule()
    {
        var source = _root + "-source";
        Directory.CreateDirectory(source);
        GitIn(source, "init", "-q");
        GitIn(source, "config", "user.email", "test@example.test");
        GitIn(source, "config", "user.name", "Test");
        File.WriteAllText(Path.Combine(source, "s.txt"), "one");
        GitIn(source, "add", ".");
        GitIn(source, "commit", "-q", "-m", "start");
        Git("-c", "protocol.file.allow=always", "submodule", "add", "-q", source, "sub");
        Git("commit", "-q", "-m", "add sub");
        var sub = Path.Combine(_root, "sub");
        GitIn(sub, "config", "user.email", "test@example.test");
        GitIn(sub, "config", "user.name", "Test");
        return sub;
    }

    [Fact]
    public async Task ASubmoduleCommitThatIsNotPinnedYetIsListedByFile()
    {
        var sub = AddSubmodule();
        File.WriteAllText(Path.Combine(sub, "t.txt"), "new");
        GitIn(sub, "add", ".");
        GitIn(sub, "commit", "-q", "-m", "inside");
        File.WriteAllText(Path.Combine(sub, "u.txt"), "untracked");

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Equal(["sub/t.txt", "sub/u.txt"], changed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task APinOnlyMoveListsTheSubmodulePath()
    {
        var sub = AddSubmodule();
        GitIn(sub, "commit", "-q", "--allow-empty", "-m", "moved");

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Equal(["sub"], changed);
    }

    [Fact]
    public async Task ASubmoduleAddedInTheLastCommitIsComparedWithTheEmptyTree()
    {
        AddSubmodule();

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Contains("sub/s.txt", changed);
    }

    [Fact]
    public async Task AGitlinkWhoseCommitIsMissingIsAnError()
    {
        AddSubmodule();
        Git("update-index", "--cacheinfo", "160000," + new string('1', 40) + ",sub");
        Git("commit", "-q", "-m", "bad pin");
        File.WriteAllText(Path.Combine(_root, "a.txt"), "dirty");

        await Assert.ThrowsAsync<InvalidOperationException>(() => GitChangedFiles.OfAsync(_root, CancellationToken.None));
    }

    [Fact]
    public async Task AnUninitialisedSubmoduleIsSkippedWithAWarning()
    {
        AddSubmodule();
        Git("submodule", "deinit", "-f", "sub");
        var warnings = new List<string>();

        await GitChangedFiles.OfAsync(_root, CancellationToken.None, warnings);

        Assert.Contains("sub", Assert.Single(warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModifiedUntrackedAndDeletedFilesAreListed()
    {
        File.WriteAllText(Path.Combine(_root, "a.txt"), "changed");
        File.WriteAllText(Path.Combine(_root, "new.txt"), "fresh");
        File.Delete(Path.Combine(_root, "gone.txt"));

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Contains("a.txt", changed);
        Assert.Contains("new.txt", changed);
        Assert.Contains("gone.txt", changed);
    }

    [Fact]
    public async Task ANonAsciiNameIsListedAsItIs()
    {
        File.WriteAllText(Path.Combine(_root, "é.cs"), "x");

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Contains("é.cs", changed);
    }

    [Theory]
    [InlineData("{ \"gateCommands\": [\"dotnet list App.sln package --outdated\", \"pip list --outdated\"] }")]
    [InlineData("{ \"packageUpdates\": false, \"gateCommands\": [\"dotnet list App.sln package --outdated\", \"pip list --outdated\"] }")]
    public async Task OnlyTheDotnetOutdatedCommandIsMetByTheUpdateStep(string rules)
    {
        File.WriteAllText(Path.Combine(_root, "App.sln"), string.Empty);
        Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));
        File.WriteAllText(Path.Combine(_root, ".aidevhelpers", "repo-rules.json"), rules);

        using var reply = System.Text.Json.JsonDocument.Parse(await GateTools.GatePlan(_root));

        var missing = reply.RootElement.GetProperty("missingRequiredCommands").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Equal(["pip list --outdated"], missing);
    }

    [Theory]
    [InlineData("full", "echo \"full marker\"")]
    [InlineData("lite", "echo \"lite marker\"")]
    public async Task EachModeReadsItsOwnBlockAndShowsTheQuotedCommand(string mode, string expected)
    {
        var reference = Path.Combine(_root, ".claude", "reference");
        Directory.CreateDirectory(reference);
        File.WriteAllText(Path.Combine(reference, "full-gate.md"), "```gate\necho \"full marker\"\n```\n");
        File.WriteAllText(Path.Combine(reference, "lite-gate.md"), "```lite\necho \"lite marker\"\n```\n");

        using var reply = System.Text.Json.JsonDocument.Parse(await GateTools.GatePlan(_root, mode));

        var command = Assert.Single(reply.RootElement.GetProperty("steps").EnumerateArray()).GetProperty("command").GetString();
        Assert.Equal(expected, command);
    }

    [Fact]
    public async Task CleanTreeComparesWithThePreviousCommit()
    {
        // With a clean tree and a previous commit, the base is HEAD~1, so only the last commit's files are listed.
        File.WriteAllText(Path.Combine(_root, "b.txt"), "three");
        Git("add", ".");
        Git("commit", "-q", "-m", "second");

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Equal(["b.txt"], changed);
    }
}
