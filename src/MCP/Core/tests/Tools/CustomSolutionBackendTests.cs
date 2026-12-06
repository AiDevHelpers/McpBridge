namespace AiDevHelpers.MCP.Core.Tests.Tools;

using AiDevHelpers.IdeHelpers.Common;
using AiDevHelpers.IdeHelpers.Core;
using Xunit;

public sealed class CustomSolutionBackendTests : IDisposable
{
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

    [Fact]
    public async Task AWrongPinIsRefusedBeforeAnythingRuns()
    {
        var exe = Path.Combine(_dir, "backend.exe");
        File.WriteAllText(exe, "not really a backend");
        var backend = new CustomSolutionBackend(new CustomBackendEntry("mine", exe, [], new string('0', 64)));

        var result = await backend.CreateAsync(Create(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("pinned", result.Detail);
    }

    [Fact]
    public async Task AMissingBackendFileIsReportedNotThrown()
    {
        var exe = Path.Combine(_dir, "gone.exe");
        var backend = new CustomSolutionBackend(new CustomBackendEntry("mine", exe, [], new string('0', 64)));

        var result = await backend.CreateAsync(Create(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("not found", result.Detail);
    }
}

