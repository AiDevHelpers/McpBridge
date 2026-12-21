using AiDevHelpers.Helpers.CodeIndexHelper;
using AiDevHelpers.MCP.Core.Tests.Services;
using Microsoft.Extensions.Options;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class CodeIndexHostedServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ctx-host-" + Guid.NewGuid().ToString("N"));

    public CodeIndexHostedServiceTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src", "App"));
        File.WriteAllText(Path.Combine(_root, "src", "App", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(_root, "src", "App", "Thing.cs"), "namespace N { public class HostedThing { } }");
        File.WriteAllText(Path.Combine(_root, "src", "App.sln"), "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"App\\App.csproj\", \"{" + Guid.NewGuid() + "}\"\nEndProject\n");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_root, true);
    }

    [Fact(Timeout = 60000)]
    public async Task NoRootsMeansNoBackgroundIndexer()
    {
        using var service = new CodeIndexHostedService(Options.Create(new CodeIndexOptions()), new FakeIdeBridge());

        await service.StartAsync(CancellationToken.None);

        Assert.Null(service.Coordinator);
    }

    [Fact(Timeout = 60000)]
    public async Task ConfiguredRootsAreIndexedInTheBackgroundAndQueryable()
    {
        var options = new CodeIndexOptions { Roots = [Path.Combine(_root, "src")], IndexDirectory = Path.Combine(_root, "idx"), DebounceMilliseconds = 50 };
        using var service = new CodeIndexHostedService(Options.Create(options), new FakeIdeBridge());

        await service.StartAsync(CancellationToken.None);

        var solution = Path.Combine(_root, "src", "App.sln");
        var done = false;
        for (var i = 0; i < 100 && !done; i++)
        {
            await Task.Delay(100);
            done = service.Coordinator!.Query(solution, "hosted thing", 5).Completeness.Layer == IndexLayer.L2;
        }

        Assert.True(done, "the background indexer did not finish within 10 seconds");
        await service.StopAsync(CancellationToken.None);
        Assert.Null(service.Coordinator);
    }
}
