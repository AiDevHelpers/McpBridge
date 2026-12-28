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
        if (!Directory.Exists(_root))
        {
            return;
        }

        // Git marks its object files read-only on Windows; clear that before deleting.
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private void Git(params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = _root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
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
