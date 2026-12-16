namespace AiDevHelpers.MCP.Core.Tests.Tools;

using AiDevHelpers.IdeHelpers.Common;
using AiDevHelpers.IdeHelpers.Core;
using Xunit;

public sealed class CustomSolutionBackendTests : IDisposable
{
    [Fact(Timeout = 60000)]
    public async Task ACorrectlyPinnedBackendCreatesTheSolutionOverStdio()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "testbackend", "TestBackend.exe");
        Assert.True(File.Exists(exe), "The test backend was not published next to the test output.");
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(exe))).ToLowerInvariant();
        var backend = new CustomSolutionBackend(new CustomBackendEntry("mine", exe, [], sha));

        var result = await backend.CreateAsync(Create(), CancellationToken.None);

        Assert.True(result.Success, result.Detail);
        Assert.True(File.Exists(Path.Combine(_dir, "Lib.slnx")));
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "custom-backend-" + Guid.NewGuid().ToString("N"));

    public CustomSolutionBackendTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private SolutionCreate Create() => new(_dir, "Lib", "sln", "slnx", "", _dir);

    [Fact(Timeout = 60000)]
    public async Task AWrongPinIsRefusedBeforeAnythingRuns()
    {
        var exe = Path.Combine(_dir, "backend.exe");
        File.WriteAllText(exe, "not really a backend");
        var backend = new CustomSolutionBackend(new CustomBackendEntry("mine", exe, [], new string('0', 64)));

        var result = await backend.CreateAsync(Create(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("pinned", result.Detail);
    }

    [Fact(Timeout = 60000)]
    public async Task AMissingBackendFileIsReportedNotThrown()
    {
        var exe = Path.Combine(_dir, "gone.exe");
        var backend = new CustomSolutionBackend(new CustomBackendEntry("mine", exe, [], new string('0', 64)));

        var result = await backend.CreateAsync(Create(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("not found", result.Detail);
    }
}

