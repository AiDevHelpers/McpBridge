using System.Text.Json;
using AiDevHelpers.MCP.Core.Tools;
using AiDevHelpers.MCP.Core.Tests.Services;
using Microsoft.Extensions.Options;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class CodeIndexToolsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ctx-tools-" + Guid.NewGuid().ToString("N"));
    private readonly string _solution;
    private readonly CodeIndexTools _tools;

    public CodeIndexToolsTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "vf", "Auth"));
        File.WriteAllText(Path.Combine(_root, "vf", "VideoForensics.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(
            Path.Combine(_root, "vf", "Auth", "RingAuthenticator.cs"),
            "namespace Forensics.Auth { public class RingAuthenticator { public bool Validate(string ring) => ring.Length > 3; private const string Password = \"Sup3rS3cretValue9\"; } }");
        File.WriteAllText(Path.Combine(_root, "vf", "Invoice.cs"), "namespace Forensics { public class Invoice { } }");
        _solution = Path.Combine(_root, "VideoForensics.sln");
        File.WriteAllText(_solution, "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"VideoForensics\", \"vf\\VideoForensics.csproj\", \"{" + Guid.NewGuid() + "}\"\nEndProject\n");
        _tools = new CodeIndexTools(new FakeIdeBridge(), Options.Create(new CodeIndexOptions { IndexDirectory = Path.Combine(_root, "index") }));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) // git object files are read-only
            File.SetAttributes(file, FileAttributes.Normal);

        Directory.Delete(_root, true);
    }

    [Fact]
    public void ExampleTaskReturnsSeedsLinkedCodeAndCompleteness()
    {
        using var doc = JsonDocument.Parse(_tools.CodeContext(_solution, "fix the ring auth in videoforensics"));

        var root = doc.RootElement;
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal("L2", root.GetProperty("completeness").GetProperty("layer").GetString());
        var entries = root.GetProperty("entries").EnumerateArray().ToList();
        Assert.Equal("RingAuthenticator", entries[0].GetProperty("name").GetString());
        Assert.StartsWith("seed", entries[0].GetProperty("why")[0].GetString());
        var validate = entries.First(e => e.GetProperty("name").GetString() == "Validate");
        Assert.Contains(validate.GetProperty("why").EnumerateArray(), w => w.GetString()!.Contains("RingAuthenticator"));
    }

    [Fact]
    public void BudgetIsHonoured()
    {
        using var doc = JsonDocument.Parse(_tools.CodeContext(_solution, "ring auth", 60));

        Assert.True(doc.RootElement.GetProperty("usedTokens").GetInt32() <= 60);
        Assert.Equal(60, doc.RootElement.GetProperty("budgetTokens").GetInt32());
    }

    [Fact]
    public void SecretNeverAppearsInAReply()
    {
        var reply = _tools.CodeContext(_solution, "password ring auth key") + _tools.GetSymbol(_solution, "T:Forensics.Auth.RingAuthenticator");

        Assert.DoesNotContain("Sup3rS3cretValue9", reply, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GetSymbolReturnsTypeWithMembers()
    {
        using var doc = JsonDocument.Parse(_tools.GetSymbol(_solution, "T:Forensics.Auth.RingAuthenticator"));

        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains(doc.RootElement.GetProperty("members").EnumerateArray(), m => m.GetProperty("name").GetString() == "Validate");
    }

    [Fact]
    public void UnknownSymbolIsRefusedWithCompleteness()
    {
        using var doc = JsonDocument.Parse(_tools.GetSymbol(_solution, "T:Nope.Missing"));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("not in the index", doc.RootElement.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("Video.sln", "ring")]
    [InlineData("", "ring")]
    public void RelativeOrMissingSolutionIsRefused(string solution, string query)
    {
        using var doc = JsonDocument.Parse(_tools.CodeContext(solution, query));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("full path", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public void CodeChangesOutsideGitSaysThereIsNoChangeSet()
    {
        using var doc = JsonDocument.Parse(_tools.CodeChanges(_solution));

        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Empty(doc.RootElement.GetProperty("files").EnumerateArray());
        Assert.Contains("No change set", doc.RootElement.GetProperty("note").GetString());
    }

    [Fact]
    public void CodeChangesListsFilesAndSymbolsAgainstTheConfiguredBase()
    {
        Git("init", "-q");
        Git("config", "user.email", "t@example.com");
        Git("config", "user.name", "T");
        Git("config", "commit.gpgsign", "false");
        Git("config", "core.autocrlf", "false");
        Git("add", "-A");
        Git("commit", "-qm", "base");
        Git("branch", "-M", "basebranch");
        Git("checkout", "-qb", "work");
        File.WriteAllText(Path.Combine(_root, "vf", "Fresh.cs"), "namespace Forensics { public class FreshThing { } }");
        var tools = new CodeIndexTools(new FakeIdeBridge(), Options.Create(new CodeIndexOptions { IndexDirectory = Path.Combine(_root, "index"), BaseRef = "basebranch" }));

        using var doc = JsonDocument.Parse(tools.CodeChanges(_solution));

        Assert.Equal("basebranch", doc.RootElement.GetProperty("baseRef").GetString());
        Assert.Contains(doc.RootElement.GetProperty("files").EnumerateArray(), f => f.GetProperty("path").GetString()!.EndsWith("Fresh.cs", StringComparison.Ordinal) && f.GetProperty("status").GetString() == "A");
        Assert.Contains(doc.RootElement.GetProperty("symbols").EnumerateArray(), s => s.GetProperty("name").GetString() == "FreshThing" && s.GetProperty("kind").GetString() == "Added");
    }

    private sealed class FakeBuffers(params (string Path, string Text)[] dirty) : IBufferSource
    {
        public List<(string Path, string Text)> Dirty { get; } = [.. dirty];

        public IReadOnlyList<(string Path, string Text)> GetDirty(string solutionPath) => Dirty.ToList();
    }

    [Fact]
    public void AnUnsavedEditorBufferAnswersCodeContextUntilItIsNoLongerDirty()
    {
        var file = Path.Combine(_root, "vf", "Invoice.cs");
        var buffers = new FakeBuffers((file, "namespace Forensics { public class Receipt { } }"))
        {
        };
        var tools = new CodeIndexTools(new FakeIdeBridge(), Options.Create(new CodeIndexOptions { IndexDirectory = Path.Combine(_root, "index") })) { BufferSource = buffers };

        Assert.Contains("Receipt", tools.CodeContext(_solution, "receipt"));

        buffers.Dirty.Clear();

        Assert.DoesNotContain("Receipt", tools.CodeContext(_solution, "receipt"));
    }

    [Fact]
    public void EditorBuffersAreIgnoredWhenTurnedOff()
    {
        var file = Path.Combine(_root, "vf", "Invoice.cs");
        var tools = new CodeIndexTools(new FakeIdeBridge(), Options.Create(new CodeIndexOptions { IndexDirectory = Path.Combine(_root, "index"), UseEditorBuffers = false }))
        {
            BufferSource = new FakeBuffers((file, "namespace Forensics { public class Receipt { } }")),
        };

        Assert.DoesNotContain("Receipt", tools.CodeContext(_solution, "receipt"));
    }

    [Fact]
    public void CodeRefreshRereadsChangedFilesAgainstTheBase()
    {
        Git("init", "-q");
        Git("config", "user.email", "t@example.com");
        Git("config", "user.name", "T");
        Git("config", "commit.gpgsign", "false");
        Git("config", "core.autocrlf", "false");
        Git("add", "-A");
        Git("commit", "-qm", "base");
        Git("branch", "-M", "basebranch");
        Git("checkout", "-qb", "work");
        var tools = new CodeIndexTools(new FakeIdeBridge(), Options.Create(new CodeIndexOptions { IndexDirectory = Path.Combine(_root, "index"), BaseRef = "basebranch" })) { BufferSource = new FakeBuffers() };
        tools.CodeContext(_solution, "invoice");

        File.WriteAllText(Path.Combine(_root, "vf", "Invoice.cs"), "namespace Forensics { public class Statement { } }");
        using var doc = JsonDocument.Parse(tools.CodeRefresh(_solution));

        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("changedFiles").GetInt32() >= 1);
        Assert.Contains("Statement", tools.CodeContext(_solution, "statement"));
    }

    [Fact]
    public void CodeRefreshOutsideAGitWorkTreeSaysSoAndChangesNothing()
    {
        using var doc = JsonDocument.Parse(_tools.CodeRefresh(_solution));

        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(0, doc.RootElement.GetProperty("refreshed").GetInt32());
    }

    private void Git(params string[] args)
    {
        var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = _root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        using var process = System.Diagnostics.Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public void EmptyQueryIsRefused()
    {
        using var doc = JsonDocument.Parse(_tools.CodeContext(_solution, "  "));

        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("empty", doc.RootElement.GetProperty("error").GetString());
    }
}
