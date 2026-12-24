using AiDevHelpers.Common.Terminals;
using Xunit;

namespace AiDevHelpers.Common.Tests;

/// <summary>A virus scanner can hold a file just written without delete sharing; replacing it waits that out.</summary>
public sealed class HeldFileReplaceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("held-replace-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task UpdateUserFile_WaitsOutABriefHoldOnTheFile()
    {
        RepoSettingsFile.UpdateUserFile(_dir, root => root["first"] = 1);
        var held = new FileStream(RepoSettingsFile.UserFilePath(_dir), FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Delay(300).ContinueWith(_ => held.Dispose(), TaskScheduler.Default);

        RepoSettingsFile.UpdateUserFile(_dir, root => root["second"] = 2);

        await release;
        Assert.Contains("second", File.ReadAllText(RepoSettingsFile.UserFilePath(_dir)));
    }

    [Fact]
    public async Task Register_WaitsOutABriefHoldOnTheFile()
    {
        var path = Path.Combine(_dir, "terminals.json");
        var registry = new TerminalRegistry(path);
        registry.Register(new RegisteredTerminal("first", "First", null, null));
        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Delay(300).ContinueWith(_ => held.Dispose(), TaskScheduler.Default);

        try
        {
            registry.Register(new RegisteredTerminal("second", "Second", null, null));
        }
        finally
        {
            await release;
        }

        Assert.Contains("second", File.ReadAllText(path), StringComparison.Ordinal);
    }
}
