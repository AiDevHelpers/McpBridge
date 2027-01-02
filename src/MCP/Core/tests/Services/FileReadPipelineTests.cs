using System.IO.Pipelines;
using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// <summary>
/// file_read and file_edit through the real CallTool pipeline, in process. The temp folders sit outside any indexed repo and any
/// Claude Code folder, so the prompt behaves the same on every machine, and no test writes the real trust file.
/// </summary>
public sealed class FileReadPipelineTests : IDisposable
{
    private readonly string _work = Path.Combine(Path.GetTempPath(), "fr-pipe-" + Guid.NewGuid().ToString("N"));
    private readonly string _inside;
    private readonly string _outside;

    public FileReadPipelineTests()
    {
        _inside = Path.Combine(_work, "ours");
        _outside = Path.Combine(_work, "elsewhere");
        Directory.CreateDirectory(_inside);
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_inside, "in.txt"), "inside text\n");
        File.WriteAllText(Path.Combine(_outside, "out.txt"), "outside text\n");
    }

    public void Dispose() => Directory.Delete(_work, true);

    private sealed class ScriptedTray(bool approve) : IApprovalChannel
    {
        public int Asked { get; private set; }

        public string? LastTarget { get; private set; }

        public Task<ApprovalReply?> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            Asked++;
            LastTarget = request.Target;
            return Task.FromResult<ApprovalReply?>(new ApprovalReply(request.Nonce, request.ArgumentsHash, approve));
        }
    }

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));

    // Runs the body against a server that has the real tools, the real gate and the given answer to each prompt.
    private async Task WithServer(bool approve, Func<McpClient, ScriptedTray, Task> body)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        // The configured approval root is the one folder that runs without a prompt.
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Approval:WorkspaceRoots:0"] = _inside }).Build();
        services.AddSingleton<IConfiguration>(config);
        var builder = services.AddAiDevHelpersMcp(config);
        var tray = new ScriptedTray(approve);
        services.AddSingleton<IApprovalChannel>(tray);
        var toServer = new Pipe();
        var toClient = new Pipe();
        builder.WithStreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        await using var provider = services.BuildServiceProvider();
        await using var server = provider.GetRequiredService<McpServer>();
        using var stop = new CancellationTokenSource();
        var running = server.RunAsync(stop.Token);
        await using var client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()));

        await body(client, tray);

        await stop.CancelAsync();
        await Task.WhenAny(running);
    }

    private static Dictionary<string, object?> Read(string? root, string filePath, int? startLine = null, int? endLine = null)
    {
        var args = new Dictionary<string, object?> { ["filePath"] = filePath, ["reason"] = "test" };
        if (root is not null)
        {
            args["root"] = root;
        }

        if (startLine is not null)
        {
            args["startLine"] = startLine;
        }

        if (endLine is not null)
        {
            args["endLine"] = endLine;
        }

        return args;
    }

    [Fact]
    public Task A_read_inside_our_root_asks_nothing()
        => WithServer(approve: false, async (client, tray) =>
        {
            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, "in.txt")));

            Assert.Contains("inside text", reply);
            Assert.Equal(0, tray.Asked);
        });

    [Fact]
    public Task A_read_outside_our_root_is_refused_when_the_person_says_no_and_reads_nothing()
        => WithServer(approve: false, async (client, tray) =>
        {
            var result = await client.CallToolAsync("file_read", Read(_inside, Path.Combine(_outside, "out.txt")));

            Assert.Equal(1, tray.Asked);
            Assert.DoesNotContain("outside text", Text(result));
            Assert.Equal(Path.Combine(_outside, "out.txt"), tray.LastTarget);
        });

    [Fact]
    public Task A_read_outside_our_root_returns_the_text_when_the_person_says_yes()
        => WithServer(approve: true, async (client, tray) =>
        {
            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, Path.Combine(_outside, "out.txt"))));

            Assert.Equal(1, tray.Asked);
            Assert.Contains("outside text", reply);
        });

    [Fact]
    public async Task file_read_with_no_root_and_no_locked_repo_is_refused()
    {
        // The server's folder is a repo in this checkout, and a lock from it is trusted. Run from a folder that is no repo, so no lock exists.
        var previous = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_work);
        try
        {
            await WithServer(approve: true, async (client, tray) =>
            {
                var reply = Text(await client.CallToolAsync("file_read", Read(null, Path.Combine(_inside, "in.txt"))));

                Assert.Contains("\"ok\":false", reply);
                Assert.DoesNotContain("inside text", reply);
            });
        }
        finally
        {
            Directory.SetCurrentDirectory(previous);
        }
    }

    [Fact]
    public Task A_denied_file_edit_outside_our_root_writes_nothing()
        => WithServer(approve: false, async (client, tray) =>
        {
            var target = Path.Combine(_outside, "out.txt");
            var reply = Text(await client.CallToolAsync("file_edit", new Dictionary<string, object?>
            {
                ["root"] = _inside,
                ["editAction"] = "apply",
                ["filePath"] = target,
                ["oldText"] = "outside",
                ["newText"] = "changed",
                ["reason"] = "test",
            }));

            Assert.Equal(1, tray.Asked);
            Assert.Contains("refused", reply);
            Assert.Equal("outside text\n", File.ReadAllText(target));
        });

    [Fact]
    public Task An_approved_file_read_reply_is_valid_json_with_the_window_fields()
        => WithServer(approve: true, async (client, tray) =>
        {
            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, "in.txt", 1, 1)));

            var doc = JsonDocument.Parse(reply).RootElement;
            Assert.True(doc.GetProperty("ok").GetBoolean());
            Assert.Equal(1, doc.GetProperty("lineCount").GetInt32());
            Assert.Equal("inside text", doc.GetProperty("lines")[0].GetProperty("text").GetString());
            Assert.Equal(0, tray.Asked);
        });
}
