using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class SecretRunToolsTests
{
    private sealed class FakeRunner : IElevSecretRunner
    {
        public IReadOnlyList<string>? Seen { get; private set; }

        public Task<ElevRunResult> RunSecretAsync(string projectRoot, string secret, string executable, string host, string delivery, IReadOnlyList<string> args, CancellationToken ct)
        {
            Seen = [projectRoot, secret, executable, host, delivery, .. args];
            return Task.FromResult(new ElevRunResult(0, "pushed"));
        }
    }

    [Fact]
    public async Task TheRequestGoesThroughByNameOnly()
    {
        var runner = new FakeRunner();

        var text = await new SecretRunTools(runner).SecretRun(@"C:\repo", "nuget-key", @"C:\tools\nuget.exe", "api.nuget.org", args: ["push"]);

        Assert.Equal([@"C:\repo", "nuget-key", @"C:\tools\nuget.exe", "api.nuget.org", "stdin", "push"], runner.Seen!);
        Assert.Contains("pushed", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingFieldRunsNothing()
    {
        var runner = new FakeRunner();

        await new SecretRunTools(runner).SecretRun(@"C:\repo", "", @"C:\tools\nuget.exe", "api.nuget.org");

        Assert.Null(runner.Seen);
    }
}
