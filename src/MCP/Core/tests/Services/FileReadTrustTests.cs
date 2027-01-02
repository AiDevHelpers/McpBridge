using System.Text.Json;
using AiDevHelpers.MCP.Core.Services;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// <summary>The trusted root, the path gate for file_read and file_edit, and the no-root refusal.</summary>
public sealed class FileReadTrustTests
{
    private static readonly string RootA = Path.Combine(Path.GetTempPath(), "trust-a");
    private static readonly string RootB = Path.Combine(Path.GetTempPath(), "trust-b");

    private static string Json(object o) => JsonSerializer.Serialize(o);

    [Fact]
    public void An_explicit_root_never_replaces_the_trusted_root()
    {
        var locks = new ToolsetSessionLock();
        var first = locks.Lock("s", RootA, () => ("path-a", Array.Empty<string>()), trusted: true);

        var second = locks.Lock("s", RootB, () => ("path-b", Array.Empty<string>()), trusted: false);

        Assert.Equal(RootB, second.RepoRoot);
        Assert.Equal(RootA, second.TrustedRoot);
        Assert.Equal(RootA, first.TrustedRoot);
    }

    [Fact]
    public void A_lock_taken_with_no_trust_has_no_trusted_root()
    {
        var locks = new ToolsetSessionLock();

        var lock1 = locks.Lock("s", RootB, () => ("path-b", Array.Empty<string>()), trusted: false);

        Assert.Null(lock1.TrustedRoot);
    }

    [Fact]
    public void Root_to_inject_uses_the_trusted_root_and_treats_blank_as_omitted()
    {
        Assert.Equal(RootA, FileEditLockedRoot.RootToInject("file_read", new Dictionary<string, JsonElement>(), RootA));
        Assert.Equal(RootA, FileEditLockedRoot.RootToInject("file_edit", new Dictionary<string, JsonElement>
        {
            ["root"] = JsonSerializer.SerializeToElement("  "),
        }, RootA));
        Assert.Null(FileEditLockedRoot.RootToInject("file_read", new Dictionary<string, JsonElement>
        {
            ["root"] = JsonSerializer.SerializeToElement(RootB),
        }, RootA));
    }

    [Fact]
    public void A_path_outside_our_roots_asks_for_file_read()
    {
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere", "x.txt");

        Assert.True(ApprovalScope.GateAsks("file_read", Json(new { root = RootA, filePath = outside }), [RootA], [], false));
    }

    [Fact]
    public void A_path_inside_our_roots_does_not_ask_for_file_read()
    {
        Assert.False(ApprovalScope.GateAsks("file_read", Json(new { root = RootA, filePath = "src/x.txt" }), [RootA], [], false));
    }

    [Fact]
    public void A_relative_path_is_checked_against_the_call_root_for_file_edit()
    {
        Assert.False(ApprovalScope.GateAsks("file_edit", Json(new { root = RootA, filePath = "src/x.cs" }), [RootA], [], false));
        Assert.True(ApprovalScope.GateAsks("file_edit", Json(new { root = RootA, filePath = "../up.txt" }), [RootA], [], false));
    }

    [Fact]
    public void A_rollback_target_outside_our_roots_asks()
    {
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere", "restore.txt");

        Assert.True(ApprovalScope.GateAsks("file_edit", Json(new { root = RootA, targetFilePath = outside }), [RootA], [], false));
    }

    [Fact]
    public void The_path_gate_does_not_widen_to_other_tools()
    {
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere", "x.txt");

        // An unknown tool keeps asking (fail closed); the path gate adds no new tools.
        Assert.True(ApprovalScope.GateAsks("some_unknown_tool", Json(new { filePath = outside }), [RootA], [], false));
        Assert.False(ApprovalScope.PathGated("script_run"));
    }

    [Fact]
    public void A_link_inside_our_root_that_points_outside_is_refused_without_a_prompt()
    {
        var work = Path.Combine(Path.GetTempPath(), "linkout-" + Guid.NewGuid().ToString("N"));
        var ours = Path.Combine(work, "ours");
        var outside = Path.Combine(work, "outside");
        Directory.CreateDirectory(ours);
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "secret\n");
        var junction = Path.Combine(ours, "link");
        try
        {
            var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", $"/c mklink /J \"{junction}\" \"{outside}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            made!.WaitForExit();
            if (made.ExitCode != 0)
            {
                return; // No junction rights here: nothing to check.
            }

            var args = Json(new { root = ours, filePath = Path.Combine("link", "secret.txt") });

            Assert.False(ApprovalScope.GateAsks("file_read", args, [ours], [], false));
            Assert.False(AiDevHelpers.Helpers.FileEditHelper.FileTextReader.Read(Path.Combine("link", "secret.txt"), ours).Ok);
        }
        finally
        {
            if (Directory.Exists(junction))
            {
                Directory.Delete(junction);
            }

            Directory.Delete(work, true);
        }
    }

    [Fact]
    public void A_junction_inside_our_root_that_points_outside_asks()
    {
        var work = Path.Combine(Path.GetTempPath(), "junction-" + Guid.NewGuid().ToString("N"));
        var ours = Path.Combine(work, "ours");
        var outside = Path.Combine(work, "outside");
        Directory.CreateDirectory(ours);
        Directory.CreateDirectory(outside);
        var junction = Path.Combine(ours, "link");
        try
        {
            var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", $"/c mklink /J \"{junction}\" \"{outside}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            made!.WaitForExit();
            if (made.ExitCode != 0)
            {
                return; // No junction rights here: nothing to check.
            }

            Assert.True(ApprovalScope.GateAsks("file_read", Json(new { root = junction, filePath = "x.txt" }), [ours], [], false));
        }
        finally
        {
            if (Directory.Exists(junction))
            {
                Directory.Delete(junction);
            }

            Directory.Delete(work, true);
        }
    }

    [Fact]
    public void file_read_with_no_root_is_refused()
    {
        var reply = new FileReadTools(new AiDevHelpers.Helpers.FileEditHelper.FileTypeRouter()).FileRead("x.txt", root: null);

        Assert.Contains("\"ok\":false", reply);
    }

    [Fact]
    public void file_read_reads_a_line_range_inside_the_root()
    {
        var root = Path.Combine(Path.GetTempPath(), "fr-tool-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "a.txt"), "1\n2\n3\n");

            var reply = JsonDocument.Parse(new FileReadTools(new AiDevHelpers.Helpers.FileEditHelper.FileTypeRouter()).FileRead("a.txt", root, 2, 2)).RootElement;

            Assert.True(reply.GetProperty("ok").GetBoolean());
            Assert.Equal(3, reply.GetProperty("lineCount").GetInt32());
            Assert.Equal("2", reply.GetProperty("lines")[0].GetProperty("text").GetString());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
