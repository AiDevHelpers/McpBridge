using System.Diagnostics;
using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

/// <summary>A throwaway git repository in the temp folder, deleted on dispose.</summary>
internal sealed class TempGitRepo : IDisposable
{
    public TempGitRepo()
    {
        RepoPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ctx-cases-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(RepoPath);
        Git("init", "-q");
        Git("config", "user.email", "test@example.com");
        Git("config", "user.name", "Test");
        Git("config", "commit.gpgsign", "false");
        Git("config", "core.autocrlf", "false"); // a worktree checkout must match the main one byte for byte
    }

    public string RepoPath { get; }

    /// <summary>Writes each file (a null content deletes it), stages everything, and commits.</summary>
    public void Commit(string message, params (string Name, string? Content)[] files)
    {
        foreach (var (name, content) in files)
        {
            var full = System.IO.Path.Combine(RepoPath, name);
            if (content is null)
                File.Delete(full);
            else
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
                File.WriteAllText(full, content);
            }
        }

        Git("add", "-A");
        Git("commit", "-q", "-m", message);
    }

    public void Dispose()
    {
        // Git marks pack files read-only, which blocks the delete.
        foreach (var file in Directory.EnumerateFiles(RepoPath, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);

        Directory.Delete(RepoPath, true);
    }

    /// <summary>Runs a git command in the repository and fails the test when it fails.</summary>
    public void Run(params string[] args) => Git(args);

    private void Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = RepoPath, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);

        using var process = Process.Start(info)!;
        process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error);
    }
}
