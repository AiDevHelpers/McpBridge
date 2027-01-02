using System.IO.Pipelines;
using System.Text.Json;
using AiDevHelpers.Helpers.FileEditHelper;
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
[Collection("ProcessCurrentDirectory")]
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

    public void Dispose()
    {
        // A junction is removed on its own first, so the recursive delete never walks into its target.
        foreach (var link in Directory.EnumerateDirectories(_inside).Where(IsLink))
        {
            Directory.Delete(link, false);
        }

        Directory.Delete(_work, true);
    }

    private static bool IsLink(string path) => new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint);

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
    private sealed class ServingHelper : IFileTypeHelper
    {
        public IReadOnlyCollection<string> Extensions { get; } = [".fakeread"];

        public bool CanHandle(EditOperation op) => false;

        public Task<FilePlan> PlanAsync(EditOperation op, string fullPath, string content, CancellationToken ct) =>
            Task.FromResult(new FilePlan(null, 0, "not used"));

        public FileReadResult? TryRead(string fullPath, int? startLine, int? endLine) =>
            new(true, null, fullPath, "served-by-helper", 0, null, "none", 1, null, null, [new FileLine(1, "served by helper")]);
    }

    private async Task WithServer(bool approve, Func<McpClient, ScriptedTray, Task> body, bool withServingHelper = false)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        if (withServingHelper)
        {
            services.AddSingleton<IFileTypeHelper>(new ServingHelper());
        }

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
    public Task A_read_by_absolute_path_inside_our_root_asks_nothing()
        => WithServer(approve: false, async (client, tray) =>
        {
            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, Path.GetFullPath(Path.Combine(_inside, "in.txt")))));

            Assert.Contains("inside text", reply);
            Assert.Equal(0, tray.Asked);
        });

    [Fact]
    public Task A_dot_dot_path_that_leaves_our_root_asks_and_reads_nothing_when_denied()
        => WithServer(approve: false, async (client, tray) =>
        {
            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, Path.Combine(_inside, "..", "elsewhere", "out.txt"))));

            Assert.Equal(1, tray.Asked);
            Assert.DoesNotContain("outside text", reply);
            Assert.Equal(Path.GetFullPath(Path.Combine(_outside, "out.txt")), tray.LastTarget);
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

    [Fact]
    public Task A_dot_dot_path_that_leaves_the_root_asks_and_reads_nothing_when_refused()
        => WithServer(approve: false, async (client, tray) =>
        {
            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, Path.Combine("..", "elsewhere", "out.txt"))));

            Assert.Equal(1, tray.Asked);
            Assert.DoesNotContain("outside text", reply);
        });

    [Fact]
    public Task A_lone_carriage_return_file_is_refused_through_the_pipeline()
        => WithServer(approve: true, async (client, tray) =>
        {
            File.WriteAllBytes(Path.Combine(_inside, "cr.txt"), [0x61, 0x0D, 0x62]);

            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, "cr.txt")));

            Assert.Contains("\"ok\":false", reply);
            Assert.Equal(0, tray.Asked);
        });

    [Fact]
    public Task A_link_inside_the_root_that_points_inside_reads_without_a_prompt()
        => WithServer(approve: false, async (client, tray) =>
        {
            var target = Path.Combine(_inside, "real");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "x.txt"), "linked text\n");
            var link = Path.Combine(_inside, "alias");
            if (!MakeJunction(link, target))
            {
                return; // No junction rights here: nothing to check.
            }

            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, Path.Combine("alias", "x.txt"))));

            Assert.Contains("linked text", reply);
            Assert.Equal(0, tray.Asked);
        });

    [Fact]
    public Task A_link_inside_the_root_that_points_outside_is_refused_without_a_prompt()
        => WithServer(approve: true, async (client, tray) =>
        {
            var link = Path.Combine(_inside, "out");
            if (!MakeJunction(link, _outside))
            {
                return; // No junction rights here: nothing to check.
            }

            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, Path.Combine("out", "out.txt"))));

            Assert.Contains("\"ok\":false", reply);
            Assert.DoesNotContain("outside text", reply);
            Assert.Equal(0, tray.Asked);
        });

    [Fact]
    public Task A_helper_that_claims_the_type_serves_file_read_after_the_guard()
        => WithServer(approve: false, async (client, tray) =>
        {
            File.WriteAllText(Path.Combine(_inside, "note.fakeread"), "raw\n");

            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, "note.fakeread")));

            Assert.Contains("served by helper", reply);
            Assert.Contains("served-by-helper", reply);
            Assert.Equal(0, tray.Asked);
        }, withServingHelper: true);

    [Fact]
    public Task A_helper_does_not_bypass_the_guard_for_a_path_outside_the_root()
        => WithServer(approve: false, async (client, tray) =>
        {
            var outsideFile = Path.Combine(_outside, "outside.fakeread");
            File.WriteAllText(outsideFile, "raw\n");

            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, outsideFile)));

            Assert.Equal(1, tray.Asked);
            Assert.DoesNotContain("served by helper", reply);
        }, withServingHelper: true);

    private static bool MakeJunction(string link, string target)
    {
        var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        made!.WaitForExit();
        return made.ExitCode == 0;
    }

    [Fact]
    public Task A_line_range_returns_only_those_lines()
        => WithServer(approve: false, async (client, tray) =>
        {
            var numbered = string.Concat(Enumerable.Range(1, 10).Select(n => $"line {n}\n"));
            File.WriteAllText(Path.Combine(_inside, "ten.txt"), numbered);

            var doc = JsonDocument.Parse(Text(await client.CallToolAsync("file_read", Read(_inside, "ten.txt", 3, 5)))).RootElement;

            Assert.True(doc.GetProperty("ok").GetBoolean());
            var lines = doc.GetProperty("lines").EnumerateArray().ToList();
            Assert.Equal(new[] { 3, 4, 5 }, lines.Select(l => l.GetProperty("n").GetInt32()).ToArray());
            Assert.Equal("line 3", lines[0].GetProperty("text").GetString());
            Assert.Equal(0, tray.Asked);
        });

    [Fact]
    public Task A_utf16_be_file_is_read_through_the_tool_with_its_encoding_named()
        => WithServer(approve: false, async (client, tray) =>
        {
            var bytes = new byte[] { 0xFE, 0xFF }.Concat(System.Text.Encoding.BigEndianUnicode.GetBytes("first\r\nsecond")).ToArray();
            File.WriteAllBytes(Path.Combine(_inside, "be.txt"), bytes);

            var doc = JsonDocument.Parse(Text(await client.CallToolAsync("file_read", Read(_inside, "be.txt")))).RootElement;

            Assert.Equal("utf-16be", doc.GetProperty("encoding").GetString());
            Assert.Equal(2, doc.GetProperty("lineCount").GetInt32());
            Assert.Equal("first", doc.GetProperty("lines")[0].GetProperty("text").GetString());
            Assert.Equal("second", doc.GetProperty("lines")[1].GetProperty("text").GetString());
        });

    [Fact]
    public Task A_large_read_is_cut_to_whole_lines_and_the_next_call_continues_from_nextLine()
        => WithServer(approve: false, async (client, tray) =>
        {
            // 2,500 lines of 200 characters: more than one read allows and more than a caller's budget holds.
            var body = string.Concat(Enumerable.Range(1, 2500).Select(n => $"line{n:D4} " + new string('x', 190) + "\n"));
            File.WriteAllText(Path.Combine(_inside, "big.txt"), body);

            var first = JsonDocument.Parse(Text(await client.CallToolAsync("file_read", Read(_inside, "big.txt")))).RootElement;

            Assert.True(first.GetProperty("ok").GetBoolean());
            Assert.True(first.GetProperty("truncated").GetBoolean());
            var kept = first.GetProperty("lines").GetArrayLength();
            Assert.True(kept > 0 && kept < 2000, $"kept {kept}");
            Assert.Equal(2500, first.GetProperty("lineCount").GetInt32());
            var next = first.GetProperty("nextLine").GetInt32();
            Assert.Equal(kept + 1, next);

            var second = JsonDocument.Parse(Text(await client.CallToolAsync("file_read", Read(_inside, "big.txt", next)))).RootElement;
            Assert.Equal($"line{next:D4} " + new string('x', 190), second.GetProperty("lines")[0].GetProperty("text").GetString());
            Assert.Equal(0, tray.Asked);
        });

    [Fact]
    public async Task A_real_file_symlink_inside_our_root_that_points_outside_is_refused_without_a_prompt()
    {
        var target = Path.Combine(_outside, "secret.txt");
        File.WriteAllText(target, "secret text\n");
        var link = Path.Combine(_inside, "secret-link.txt");
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return; // No symlink rights here: nothing to check.
        }

        await WithServer(approve: false, async (client, tray) =>
        {
            var reply = Text(await client.CallToolAsync("file_read", Read(_inside, "secret-link.txt")));

            Assert.DoesNotContain("secret text", reply);
            Assert.Equal(0, tray.Asked);
        });
    }
}
