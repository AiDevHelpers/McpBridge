using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class IndexerViewModelTests : IDisposable
{
    private sealed class FakeClient(params IndexerStatus[] statuses) : IIndexerClient
    {
        public List<IndexerStatus> Statuses { get; } = [.. statuses];

        public List<(string Kind, string? Solution)> Sent { get; } = [];

        public int Acknowledged { get; set; } = 1;

        public Task<IReadOnlyList<IndexerStatus>> StatusAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<IndexerStatus>>(Statuses.ToList());

        public Task<int> CommandAsync(string kind, string? solution, CancellationToken ct)
        {
            Sent.Add((kind, solution));
            return Task.FromResult(Acknowledged);
        }
    }

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ctx-tray-" + Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(_folder, "indexer.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private static IndexerStatus Status(int pid = 1, bool paused = false, string? current = null, int pending = 0, string? error = null, IndexerSolutionStatus[]? solutions = null) =>
        new(pid, true, paused, [@"C:\work"], pending, current, error, solutions ?? []);

    private IndexerViewModel Model(FakeClient client, Action<string>? open = null) => new(client, SettingsPath, open ?? (_ => { }));

    [Fact]
    public async Task WithNoServerTheStateIsNotRunningAndNothingCanBeDone()
    {
        var model = Model(new FakeClient());

        await model.RefreshAsync();

        Assert.Equal(IndexerState.NotRunning, model.State);
        Assert.False(model.CanPause);
        Assert.False(model.CanResume);
        Assert.Empty(model.Solutions);
    }

    [Fact]
    public async Task StateFollowsTheServersStatus()
    {
        var client = new FakeClient(Status(solutions: [new IndexerSolutionStatus(@"C:\work\A.sln", "L2", 10, 10)]));
        var model = Model(client);

        await model.RefreshAsync();
        Assert.Equal(IndexerState.Running, model.State);
        Assert.True(model.CanPause);
        Assert.False(model.CanResume);
        var row = Assert.Single(model.Solutions);
        Assert.Equal(@"C:\work\A.sln", row.Solution);
        Assert.Equal("L2", row.Layer);
        Assert.Contains("10", row.FilesText);

        client.Statuses[0] = Status(paused: true, pending: 4, error: "disk full");
        await model.RefreshAsync();
        Assert.Equal(IndexerState.Paused, model.State);
        Assert.True(model.CanResume);
        Assert.False(model.CanPause);
        Assert.Contains("4", model.QueueText);
        Assert.Contains("disk full", model.ErrorText);

        client.Statuses[0] = Status(current: "indexing");
        await model.RefreshAsync();
        Assert.Equal(IndexerState.Indexing, model.State);
    }

    [Fact]
    public async Task SeveralServersAreOneIndexerWithTheMostCompleteRowPerSolution()
    {
        var client = new FakeClient(
            Status(1, solutions: [new IndexerSolutionStatus(@"C:\work\A.sln", "L1", 3, 10)]),
            Status(2, paused: true, pending: 2, solutions: [new IndexerSolutionStatus(@"C:\work\a.sln", "L2", 10, 10), new IndexerSolutionStatus(@"C:\work\B.sln", "L0", 0, 5)]));
        var model = Model(client);

        await model.RefreshAsync();

        Assert.Equal(IndexerState.Running, model.State);
        Assert.Equal(2, model.Solutions.Count);
        Assert.Equal("L2", model.Solutions.Single(r => r.Solution.Equals(@"C:\work\A.sln", StringComparison.OrdinalIgnoreCase)).Layer);
        Assert.Contains("2", model.QueueText);
    }

    [Fact]
    public async Task ARowShowsItsCountsAndStateAndIndexingWinsOverDone()
    {
        var done = new IndexerSolutionStatus(@"C:\work\A.sln", "L2", 9, 9, "Done");
        var indexing = new IndexerSolutionStatus(@"C:\work\A.sln", "L0", 3, 9, "Indexing");
        var queued = new IndexerSolutionStatus(@"C:\work\B.sln", "None", 0, -1, "Queued");
        var model = Model(new FakeClient(Status(1, solutions: [done, queued]), Status(2, solutions: [indexing])));

        await model.RefreshAsync();

        Assert.Equal(["3 of 9", "0 of ?"], model.Solutions.Select(r => r.FilesText));
        Assert.Equal(["Indexing", "Queued"], model.Solutions.Select(r => r.StateText));
    }

    [Fact]
    public async Task PauseAndResumeCallTheServerThenRefresh()
    {
        var client = new FakeClient(Status());
        var model = Model(client);
        await model.RefreshAsync();

        await model.PauseAsync();
        await model.ResumeAsync();

        Assert.Equal([IndexerAdminWire.PauseKind, IndexerAdminWire.ResumeKind], client.Sent.Select(s => s.Kind));
    }

    [Fact]
    public async Task ReindexSendsTheSolutionAndAFailureGoesToTheMessage()
    {
        var client = new FakeClient(Status());
        var model = Model(client);
        await model.RefreshAsync();

        await model.ReindexAsync(@"C:\work\A.sln");
        Assert.Equal((IndexerAdminWire.ReindexKind, (string?)@"C:\work\A.sln"), client.Sent.Single());
        Assert.Null(model.Message);

        client.Acknowledged = 0;
        await model.ReindexAsync(@"C:\work\A.sln");
        Assert.False(string.IsNullOrEmpty(model.Message));
    }

    [Fact]
    public void RootsAndSettingsAreEditedInTheSettingsFile()
    {
        var model = Model(new FakeClient());

        Assert.True(model.AddRoot(@"C:\work\one"));
        Assert.False(model.AddRoot(@"C:\work\ONE"));
        Assert.False(model.AddRoot("relative"));
        Assert.Equal([@"C:\work\one"], model.Roots);

        model.SaveSettings(@"D:\idx", "wip");
        var onDisk = IndexerSettingsFile.Load(SettingsPath);
        Assert.Equal(@"D:\idx", onDisk.IndexDirectory);
        Assert.Equal("wip", onDisk.BaseRef);
        Assert.Equal([@"C:\work\one"], onDisk.Roots);

        Assert.True(model.RemoveRoot(@"C:\work\one"));
        Assert.Empty(model.Roots);
    }

    [Fact]
    public async Task RunningRootsAreShownInPlaceOfTheSavedOnes()
    {
        var model = Model(new FakeClient(Status()));
        model.AddRoot(@"C:\work\saved");

        await model.RefreshAsync();

        Assert.Equal([@"C:\work"], model.Roots);
    }

    [Fact]
    public void OpenIndexFolderUsesTheSavedFolderElseTheDefault()
    {
        string? opened = null;
        var model = Model(new FakeClient(), p => opened = p);

        model.OpenIndexFolder();
        Assert.EndsWith(Path.Combine("AiDevHelpers", "index"), opened);

        model.SaveSettings(@"D:\idx", null);
        model.OpenIndexFolder();
        Assert.Equal(@"D:\idx", opened);
    }
}
