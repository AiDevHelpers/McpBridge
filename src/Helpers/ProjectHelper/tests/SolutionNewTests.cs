using AiDevHelpers.Common.Processes;
using Xunit;

namespace AiDevHelpers.Helpers.ProjectHelper.Tests;

public sealed class SolutionNewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sln-" + Guid.NewGuid().ToString("N"));
    private readonly List<IReadOnlyList<string>> _calls = [];
    private int _newExit;

    public SolutionNewTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private RunCommand Run => (request, ct) =>
    {
        _calls.Add(request.Arguments);
        var args = request.Arguments;
        if (args[0] == "new" && args[1] == "list")
        {
            return Task.FromResult(new CommandResult
            {
                StdOut = "These templates matched your input: --type='solution'\n\nTemplate Name  Short Name  Language  Tags\n"
                    + "-------------  ----------  --------  ----\nMulti App      multi-app   [C#]      MAUI\n",
            });
        }

        if (args[0] == "new" && _newExit == 0)
        {
            var folder = args[Array.IndexOf(args.ToArray(), "-o") + 1];
            var name = args[Array.IndexOf(args.ToArray(), "-n") + 1];
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name + ".slnx"), "<Solution />\n");
            if (args[1] != "sln")
            {
                Directory.CreateDirectory(Path.Combine(folder, "App"));
                File.WriteAllText(Path.Combine(folder, "App", "App.csproj"), "<Project />\n");
            }

            return Task.FromResult(new CommandResult { StdOut = "created" });
        }

        return Task.FromResult(new CommandResult { ExitCode = _newExit == 0 ? 1 : _newExit, StdErr = "boom" });
    };

    private Task<SolutionPlanResult> PlanAsync(string name = "Foo", string? folder = null, string template = "sln") =>
        SolutionCreator.PlanAsync(new SolutionRequest(_root, name, folder, template), Run, CancellationToken.None);

    private Task<SolutionConfirmResult> ConfirmAsync(string token, ISolutionBackend? backend = null) =>
        SolutionCreator.ConfirmAsync(_root, token, Run, backend ?? new DotnetSolutionBackend(Run), CancellationToken.None);

    private sealed class RecordingBackend : ISolutionBackend
    {
        public List<SolutionCreate> Calls { get; } = [];

        public bool Succeed { get; set; } = true;

        public string Name => "fake";

        public Task<BackendResult> CreateAsync(SolutionCreate create, CancellationToken ct)
        {
            Calls.Add(create);
            if (Succeed)
            {
                Directory.CreateDirectory(create.FolderFull);
                File.WriteAllText(Path.Combine(create.FolderFull, create.Name + ".slnx"), "<Solution />\n");
            }

            return Task.FromResult(new BackendResult(Succeed, Succeed ? null : "fake failure"));
        }
    }

    [Fact]
    public async Task ConfirmCreatesThroughTheGivenBackend()
    {
        var backend = new RecordingBackend();
        var plan = await PlanAsync(folder: "src/Foo");

        var result = await ConfirmAsync(plan.Token!, backend);

        Assert.True(result.Ok, result.Error);
        var call = Assert.Single(backend.Calls);
        Assert.Equal("Foo", call.Name);
        Assert.Equal("sln", call.Template);
        Assert.Equal("slnx", call.Format);
        Assert.Equal("src/Foo", call.Folder);
        Assert.DoesNotContain(_calls, a => a[0] == "new" && a[1] == "sln");
    }

    [Fact]
    public async Task BackendFailureRollsBackAndReportsItsDetail()
    {
        var backend = new RecordingBackend { Succeed = false };
        var plan = await PlanAsync(folder: "src/Foo");

        var result = await ConfirmAsync(plan.Token!, backend);

        Assert.False(result.Ok);
        Assert.Contains("fake failure", result.Error);
        Assert.False(Directory.Exists(Path.Combine(_root, "src")));
    }

    [Fact]
    public async Task ListedSolutionTemplateIsPlannedIntoItsOwnFolder()
    {
        var plan = await PlanAsync(template: "multi-app");

        Assert.NotNull(plan.Token);
        Assert.Empty(plan.Errors);
        Assert.Equal("Foo", plan.Folder);
        Assert.Null(plan.SolutionPath);
        Assert.False(Directory.Exists(Path.Combine(_root, "Foo")));
    }

    [Fact]
    public async Task SlnFormatNamesAnSlnFileAndPassesTheFormat()
    {
        var plan = await SolutionCreator.PlanAsync(new SolutionRequest(_root, "Foo", null, "sln", "sln"), Run, CancellationToken.None);

        Assert.Equal("Foo.sln", plan.SolutionPath);
    }

    [Fact]
    public async Task UnknownFormatIsRefused()
    {
        var plan = await SolutionCreator.PlanAsync(new SolutionRequest(_root, "Foo", null, "sln", "xml"), Run, CancellationToken.None);

        Assert.Null(plan.Token);
        Assert.Contains(plan.Errors, e => e.Contains("xml"));
    }

    [Fact]
    public async Task UnlistedTemplateIsRefused()
    {
        var plan = await PlanAsync(template: "nope");

        Assert.Null(plan.Token);
        Assert.Contains(plan.Errors, e => e.Contains("nope"));
    }

    [Fact]
    public async Task TemplateIntoANonEmptyFolderIsRefused()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Foo"));
        File.WriteAllText(Path.Combine(_root, "Foo", "x.txt"), "x");

        var plan = await PlanAsync(template: "multi-app");

        Assert.Null(plan.Token);
        Assert.NotEmpty(plan.Errors);
    }

    [Fact]
    public async Task ConfirmRunsTheListedTemplateAndReportsTheFiles()
    {
        var plan = await PlanAsync(template: "multi-app");

        var result = await ConfirmAsync(plan.Token!);

        Assert.True(result.Ok, result.Error);
        Assert.Contains(_calls, a => a[0] == "new" && a[1] == "multi-app" && !a.Contains("--format"));
        Assert.Contains("Foo/Foo.slnx", result.Changed);
        Assert.Contains("Foo/App/App.csproj", result.Changed);
    }

    [Fact]
    public async Task TemplateFailureRemovesTheFolder()
    {
        _newExit = 2;
        var plan = await PlanAsync(template: "multi-app");

        var result = await ConfirmAsync(plan.Token!);

        Assert.False(result.Ok);
        Assert.False(Directory.Exists(Path.Combine(_root, "Foo")));
    }

    [Fact]
    public async Task PlanNamesTheSolutionFileAndWritesNothing()
    {
        var plan = await PlanAsync(folder: "src/Foo");

        Assert.NotNull(plan.Token);
        Assert.Empty(plan.Errors);
        Assert.Equal("src/Foo/Foo.slnx", plan.SolutionPath);
        Assert.False(Directory.Exists(Path.Combine(_root, "src")));
    }

    [Fact]
    public async Task FolderDefaultsToTheRepoRoot()
    {
        var plan = await PlanAsync();

        Assert.Equal("Foo.slnx", plan.SolutionPath);
    }

    [Theory]
    [InlineData("1Foo")]
    [InlineData("Foo Bar")]
    [InlineData("")]
    public async Task InvalidNameIsRefused(string name)
    {
        var plan = await PlanAsync(name);

        Assert.Null(plan.Token);
        Assert.NotEmpty(plan.Errors);
    }

    [Theory]
    [InlineData("../out")]
    [InlineData("C:/out")]
    public async Task FolderOutsideTheRepoIsRefused(string folder)
    {
        var plan = await PlanAsync(folder: folder);

        Assert.Null(plan.Token);
        Assert.NotEmpty(plan.Errors);
    }

    [Fact]
    public async Task ExistingSolutionFileIsRefused()
    {
        File.WriteAllText(Path.Combine(_root, "Foo.slnx"), "<Solution />");

        var plan = await PlanAsync();

        Assert.Null(plan.Token);
        Assert.Contains(plan.Errors, e => e.Contains("Foo.slnx"));
    }

    [Fact]
    public async Task ConfirmCreatesTheSlnxWithDotnetNewSln()
    {
        var plan = await PlanAsync(folder: "src/Foo");

        var result = await ConfirmAsync(plan.Token!);

        Assert.True(result.Ok, result.Error);
        Assert.True(File.Exists(Path.Combine(_root, "src", "Foo", "Foo.slnx")));
        Assert.Contains(_calls, a => a[0] == "new" && a[1] == "sln" && a.Contains("--format") && a.Contains("slnx"));
        Assert.Contains("src/Foo/Foo.slnx", result.Changed);
    }

    [Fact]
    public async Task ConfirmFailureLeavesNoFolderBehind()
    {
        _newExit = 2;
        var plan = await PlanAsync(folder: "src/Foo");

        var result = await ConfirmAsync(plan.Token!);

        Assert.False(result.Ok);
        Assert.False(Directory.Exists(Path.Combine(_root, "src")) && Directory.Exists(Path.Combine(_root, "src", "Foo")));
    }

    [Fact]
    public async Task TokenIsSingleUse()
    {
        var plan = await PlanAsync();
        await ConfirmAsync(plan.Token!);

        var again = await ConfirmAsync(plan.Token!);

        Assert.False(again.Ok);
    }

    [Fact]
    public async Task ConfirmRefusesWhenTheFileAppearedAfterThePlan()
    {
        var plan = await PlanAsync();
        File.WriteAllText(Path.Combine(_root, "Foo.slnx"), "<Solution />");

        var result = await ConfirmAsync(plan.Token!);

        Assert.False(result.Ok);
        Assert.Empty(_calls);
    }
}
