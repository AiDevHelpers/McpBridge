using AiDevHelpers.Helpers.CodeIndexHelper;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

public sealed class IndexerAdminTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ctx-admin-" + Guid.NewGuid().ToString("N"));
    private readonly string _solution;

    public IndexerAdminTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "app"));
        File.WriteAllText(Path.Combine(_root, "app", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(_root, "app", "A.cs"), "namespace N { public class A { } }");
        _solution = Path.Combine(_root, "App.sln");
        File.WriteAllText(_solution, "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"app\\App.csproj\", \"{" + Guid.NewGuid() + "}\"\nEndProject\n");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_root, true);
    }

    private IndexCoordinator Coordinator() => new([_root], Path.Combine(_root, "idx"), TimeSpan.FromMilliseconds(10));

    [Fact(Timeout = 60000)]
    public async Task WithNoIndexerTheStatusSaysNotRunningAndCommandsAreRefused()
    {
        var admin = new IndexerAdmin(() => null);

        var status = IndexerAdminWire.DecodeStatusReply((await admin.AnswerAsync(IndexerAdminWire.EncodeRequest(IndexerAdminWire.StatusKind)))!);

        Assert.False(status!.Running);
        Assert.Empty(status.Solutions);
        Assert.False(IndexerAdminWire.DecodeAck((await admin.AnswerAsync(IndexerAdminWire.EncodeRequest(IndexerAdminWire.PauseKind)))!));
        Assert.False(IndexerAdminWire.DecodeAck((await admin.AnswerAsync(IndexerAdminWire.EncodeRequest(IndexerAdminWire.ReindexKind, _solution)))!));
    }

    [Fact(Timeout = 60000)]
    public async Task TheStatusListsRootsSolutionsAndTheirLayer()
    {
        using var coordinator = Coordinator();
        await coordinator.ReconcileAllAsync();
        var admin = new IndexerAdmin(() => coordinator);

        var status = IndexerAdminWire.DecodeStatusReply((await admin.AnswerAsync(IndexerAdminWire.EncodeRequest(IndexerAdminWire.StatusKind)))!)!;

        Assert.True(status.Running);
        Assert.False(status.Paused);
        Assert.Equal(Environment.ProcessId, status.Pid);
        Assert.Equal(Path.GetFullPath(_root), Assert.Single(status.Roots), ignoreCase: true);
        var solution = Assert.Single(status.Solutions);
        Assert.Equal(_solution, solution.Solution, ignoreCase: true);
        Assert.Equal("L2", solution.Layer);
        Assert.Equal(1, solution.FilesTotal);
    }

    [Fact(Timeout = 60000)]
    public async Task PauseAndResumeReachTheIndexer()
    {
        using var coordinator = Coordinator();
        await coordinator.ReconcileAllAsync();
        var admin = new IndexerAdmin(() => coordinator);

        Assert.True(IndexerAdminWire.DecodeAck((await admin.AnswerAsync(IndexerAdminWire.EncodeRequest(IndexerAdminWire.PauseKind)))!));
        Assert.True(coordinator.IsPaused);
        Assert.True(IndexerAdminWire.DecodeStatusReply((await admin.AnswerAsync(IndexerAdminWire.EncodeRequest(IndexerAdminWire.StatusKind)))!)!.Paused);

        Assert.True(IndexerAdminWire.DecodeAck((await admin.AnswerAsync(IndexerAdminWire.EncodeRequest(IndexerAdminWire.ResumeKind)))!));
        Assert.False(coordinator.IsPaused);
    }

    [Fact(Timeout = 60000)]
    public async Task ReindexParsesTheSolutionAgain()
    {
        using var coordinator = Coordinator();
        await coordinator.ReconcileAllAsync();
        var admin = new IndexerAdmin(() => coordinator);
        var parsed = 0;
        coordinator.Changed += e => parsed += e.Result?.FilesParsed ?? 0;

        Assert.True(IndexerAdminWire.DecodeAck((await admin.AnswerAsync(IndexerAdminWire.EncodeRequest(IndexerAdminWire.ReindexKind, _solution)))!));

        // The acknowledgement comes first; the run follows.
        while (Volatile.Read(ref parsed) == 0)
        {
            await Task.Delay(20);
        }

        Assert.Equal(1, parsed);
        var old = "{\"v\":1,\"kind\":\"indexer-status-reply\",\"pid\":1,\"running\":true,\"paused\":false,\"roots\":[],\"pending\":0,\"current\":null,\"lastError\":null,\"solutions\":[{\"solution\":\"A.sln\",\"layer\":\"L2\",\"filesIndexed\":1,\"filesTotal\":1}]}";
        Assert.Equal(string.Empty, IndexerAdminWire.DecodeStatusReply(old)!.Solutions[0].State);
        Assert.Equal("Done", admin.Status().Solutions.Single().State);
        Assert.False(IndexerAdminWire.DecodeAck((await admin.AnswerAsync(IndexerAdminWire.EncodeRequest(IndexerAdminWire.ReindexKind, Path.Combine(_root, "Other.sln"))))!));
    }

    [Fact(Timeout = 60000)]
    public async Task ThePipeAnswersAStatusRequestForTheSignedInUser()
    {
        using var coordinator = Coordinator();
        await coordinator.ReconcileAllAsync();
        var admin = new IndexerAdmin(() => coordinator);
        var name = IndexerAdminWire.UserPrefix() + "test" + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource();
        var serving = admin.RunAsync(name, stop.Token);

        string? reply;
        await using (var client = new System.IO.Pipes.NamedPipeClientStream(".", name, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous))
        {
            await client.ConnectAsync(5000);
            using var writer = new StreamWriter(client, new System.Text.UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, System.Text.Encoding.UTF8, false, 1024, leaveOpen: true);
            await writer.WriteLineAsync(IndexerAdminWire.EncodeRequest(IndexerAdminWire.StatusKind));
            reply = await reader.ReadLineAsync();
        }

        stop.Cancel();
        await Task.WhenAny(serving, Task.Delay(2000));

        var status = IndexerAdminWire.DecodeStatusReply(reply!)!;
        Assert.True(status.Running);
        Assert.Single(status.Solutions);
    }

    [Fact(Timeout = 60000)]
    public async Task AnUnreadableOrUnknownLineGetsNoAnswer()
    {
        var admin = new IndexerAdmin(() => null);

        Assert.Null(await admin.AnswerAsync("not json"));
        Assert.Null(await admin.AnswerAsync("{\"v\":1,\"kind\":\"bogus\"}"));
        Assert.Null(await admin.AnswerAsync("{\"v\":2,\"kind\":\"indexer-status\"}"));
    }

    [Fact]
    public void TheStatusReplyRoundTrips()
    {
        var status = new IndexerStatus(42, true, true, [@"C:\work"], 3, "indexing", "boom", [new IndexerSolutionStatus(@"C:\work\A.sln", "L1", 5, 9)]);

        var back = IndexerAdminWire.DecodeStatusReply(IndexerAdminWire.EncodeStatusReply(status))!;

        Assert.Equal(status.Pid, back.Pid);
        Assert.Equal(status.Roots, back.Roots);
        Assert.Equal("indexing", back.Current);
        Assert.Equal("boom", back.LastError);
        Assert.Equal(status.Solutions, back.Solutions);
    }

    [Fact]
    public void AReplyOfTheWrongKindOrVersionDecodesToNothing()
    {
        Assert.Null(IndexerAdminWire.DecodeStatusReply(IndexerAdminWire.EncodeAck(true)));
        Assert.False(IndexerAdminWire.DecodeAck(IndexerAdminWire.EncodeRequest(IndexerAdminWire.PauseKind)));
        Assert.False(IndexerAdminWire.DecodeAck("{\"v\":2,\"kind\":\"indexer-ack\",\"ok\":true}"));
    }

    [Fact(Timeout = 60000)]
    public async Task TheSettingsFileKeepsRootsIndexFolderAndBaseRef()
    {
        var file = Path.Combine(_root, "indexer.json");
        Assert.Empty(IndexerSettingsFile.Load(file).Roots);

        Assert.True(IndexerSettingsFile.AddRoot(file, Path.Combine(_root, "a")));
        Assert.False(IndexerSettingsFile.AddRoot(file, Path.Combine(_root, "A")), "a root is listed once, whatever its case");
        Assert.False(IndexerSettingsFile.AddRoot(file, "relative"));
        IndexerSettingsFile.Save(file, IndexerSettingsFile.Load(file) with { IndexDirectory = @"D:\idx", BaseRef = "wip" });

        var loaded = IndexerSettingsFile.Load(file);
        Assert.Equal(Path.Combine(_root, "a"), Assert.Single(loaded.Roots), ignoreCase: true);
        Assert.Equal(@"D:\idx", loaded.IndexDirectory);
        Assert.Equal("wip", loaded.BaseRef);

        Assert.True(IndexerSettingsFile.RemoveRoot(file, Path.Combine(_root, "A")));
        Assert.False(IndexerSettingsFile.RemoveRoot(file, Path.Combine(_root, "A")));
        Assert.Empty(IndexerSettingsFile.Load(file).Roots);
        await File.WriteAllTextAsync(file, "{ damaged");
        Assert.Empty(IndexerSettingsFile.Load(file).Roots);
    }
}
