using System.Diagnostics;
using AiDevHelpers.Helpers.GateHelper;
using AiDevHelpers.Helpers.PackageHelper;
using AiDevHelpers.MCP.Core.Tools;
using Xunit;
using PackageApplyResult = AiDevHelpers.Helpers.GateHelper.PackageApplyResult;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class GatePackageUpdaterTests : IDisposable
{
    private const string Props = "Directory.Packages.props";
    private readonly string _root = Directory.CreateTempSubdirectory("gate-updater").FullName;
    private readonly FakeDotnet _dotnet;

    public GatePackageUpdaterTests()
    {
        _dotnet = new FakeDotnet(_root);
        Git("init", "-q");
        Git("config", "user.email", "test@example.test");
        Git("config", "user.name", "Test");
        Git("config", "core.autocrlf", "false");
        Write("App.slnx", "<Solution />");
        Write(".gitignore", "obj/\n");
        Write("src/App.csproj", "\uFEFF<Project>\r\n  <ItemGroup><PackageReference Include=\"Lib\" Version=\"1.0.0\" /></ItemGroup>\r\n</Project>\r\n");
        Write("other.txt", "start");
        Git("add", ".");
        Git("commit", "-q", "-m", "start");
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private void Git(params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = _root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private string Full(string path) => Path.Combine(_root, path);

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(path))!);
        File.WriteAllBytes(Full(path), System.Text.Encoding.UTF8.GetBytes(text));
    }

    private sealed class FakeDotnet(string root) : IPackageRunner
    {
        public List<string> Calls { get; } = [];
        public Dictionary<string, (string Current, string Latest)> Outdated { get; } = new() { ["Lib"] = ("1.0.0", "2.0.0") };
        public Action<string> OnAdd { get; set; } = _ => { };
        public int AddExit { get; set; }

        public Task<(int ExitCode, string Output)> RunAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add(arguments[0]);
            if (arguments[0] == "add")
            {
                OnAdd(arguments[3]);
                return Task.FromResult((AddExit, AddExit == 0 ? string.Empty : "rejected"));
            }

            if (arguments[0] == "package")
            {
                return Task.FromResult((0, "{\"searchResult\":[{\"packages\":[{\"version\":\"10.0.1\"},{\"version\":\"11.0.0\"}]}]}"));
            }

            if (arguments[0] == "restore")
            {
                return Task.FromResult((0, string.Empty));
            }

            var json = System.Text.Json.JsonSerializer.Serialize(
                new
                {
                    projects = new[]
                    {
                        new
                        {
                            path = Path.Combine(root, "src", "App.csproj"),
                            frameworks = new[] { new { framework = "net10.0", topLevelPackages = Outdated.Select(p => new { id = p.Key, resolvedVersion = p.Value.Current, latestVersion = p.Value.Latest }) } },
                        },
                    },
                },
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            return Task.FromResult((0, json));
        }
    }

    private sealed class NoSupport : IPackageSupport
    {
        public Task<IReadOnlyList<string>> FrameworksAsync(string id, string version, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
    }

    private static readonly GateStep Step = new("update", "dotnet", ["App.slnx"], Kind: GateStepKind.PackageUpdate);

    private GatePackageUpdater Updater() => new(_root, _dotnet, new NoSupport());

    private void Bump(string path) => File.WriteAllText(Full(path), File.ReadAllText(Full(path)).Replace("1.0.0", "2.0.0"));

    [Fact]
    public async Task RestoresOnceAndReportsTheAppliedFilesVersionsAndProjects()
    {
        _dotnet.OnAdd = _ =>
        {
            Bump("src/App.csproj");
            Write("src/obj/App.g.props", "<Project />");
        };
        var updater = Updater();

        var ids = await updater.PlanAsync(Step);
        var applied = await updater.ApplyAsync(Step, Assert.Single(ids));

        Assert.Equal("Lib", ids[0]);
        Assert.Single(_dotnet.Calls, c => c == "restore");
        Assert.Equal(PackageApplyResult.Applied, applied.Result);
        Assert.Equal(("1.0.0", "2.0.0"), (applied.OldVersion, applied.NewVersion));
        Assert.Equal(["src/App.csproj"], applied.Files);
        Assert.Equal(["src/App.csproj"], applied.Projects);
    }

    [Fact]
    public async Task ACreatedLockFileAndACentralPropsFileAreReported()
    {
        Write(Props, "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup><PackageVersion Include=\"Lib\" Version=\"1.0.0\" /></ItemGroup></Project>");
        _dotnet.OnAdd = _ =>
        {
            Bump(Props);
            Write("src/packages.lock.json", "{}");
        };

        var applied = await Updater().ApplyAsync(Step, "Lib");

        Assert.Equal([Props, "src/packages.lock.json"], applied.Files!.OrderBy(f => f, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Missing", 0, PackageApplyResult.Skipped)]
    [InlineData("Lib", 0, PackageApplyResult.Skipped)]
    [InlineData("Lib", 1, PackageApplyResult.Failed)]
    public async Task NothingToApplyIsSkippedAndARefusalIsFailed(string id, int exit, PackageApplyResult expected)
    {
        _dotnet.AddExit = exit;

        var applied = await Updater().ApplyAsync(Step, id);

        Assert.Equal(expected, applied.Result);
        Assert.NotEqual(string.Empty, applied.Reason ?? string.Empty);
    }

    [Fact]
    public async Task ADotNetPackageStaysOnTheProjectsMajor()
    {
        _dotnet.Outdated.Clear();
        _dotnet.Outdated["Microsoft.Extensions.Logging"] = ("10.0.0", "11.0.0");
        _dotnet.OnAdd = _ => Write("src/App.csproj", "<Project />");

        var applied = await Updater().ApplyAsync(Step, "Microsoft.Extensions.Logging");

        Assert.Equal("10.0.1", applied.NewVersion);
    }

    [Fact]
    public async Task RestorePutsTheBytesBackDeletesCreatedFilesAndUnstages()
    {
        var before = File.ReadAllBytes(Full("src/App.csproj"));
        _dotnet.OnAdd = _ =>
        {
            Bump("src/App.csproj");
            Write("src/packages.lock.json", "{}");
        };
        File.WriteAllText(Full("other.txt"), "uncommitted");
        var updater = Updater();
        await updater.ApplyAsync(Step, "Lib");
        Git("add", "src/App.csproj", "src/packages.lock.json");

        await updater.RestoreAsync(Step, "Lib");

        Assert.Equal(before, File.ReadAllBytes(Full("src/App.csproj")));
        Assert.False(File.Exists(Full("src/packages.lock.json")));
        Assert.Equal("uncommitted", File.ReadAllText(Full("other.txt")));
        using var diff = Process.Start(new ProcessStartInfo("git", ["diff", "--cached", "--name-only"]) { WorkingDirectory = _root, UseShellExecute = false, RedirectStandardOutput = true })!;
        Assert.Equal(string.Empty, diff.StandardOutput.ReadToEnd().Trim());
    }

    [Fact]
    public async Task ACancelDuringApplyCanBeRestored()
    {
        var before = File.ReadAllBytes(Full("src/App.csproj"));
        _dotnet.OnAdd = _ =>
        {
            Bump("src/App.csproj");
            throw new OperationCanceledException();
        };
        var updater = Updater();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => updater.ApplyAsync(Step, "Lib"));
        await updater.RestoreAsync(Step, "Lib");

        Assert.Equal(before, File.ReadAllBytes(Full("src/App.csproj")));
    }

    [Fact]
    public async Task ALockedFileIsReportedAndTheOtherIsStillRestored()
    {
        Write("src/A.props", "<Project><!-- 1.0.0 --></Project>");
        _dotnet.OnAdd = _ =>
        {
            Bump("src/A.props");
            Bump("src/App.csproj");
        };
        var updater = Updater();
        await updater.ApplyAsync(Step, "Lib");

        Exception error;
        using (new FileStream(Full("src/A.props"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            error = await Assert.ThrowsAnyAsync<Exception>(() => updater.RestoreAsync(Step, "Lib"));
        }

        Assert.Contains("A.props", error.Message);
        Assert.Contains("1.0.0", File.ReadAllText(Full("src/App.csproj")));
    }

    [Fact]
    public async Task FilesUnderAnExcludedSubmoduleAreNeverTouched()
    {
        Write("external/S/S.csproj", "<Project />");
        var step = Step with { Arguments = ["App.slnx", "--exclude", "external/S"] };
        _dotnet.OnAdd = _ =>
        {
            Bump("src/App.csproj");
            Write("external/S/S.csproj", "changed");
        };

        var applied = await Updater().ApplyAsync(step, "Lib");

        Assert.Equal(["src/App.csproj"], applied.Files);
    }
}

public sealed class GateCommitterTests : IDisposable
{
    private readonly string _base = Directory.CreateTempSubdirectory("gate-commit").FullName;
    private readonly string _root;

    public GateCommitterTests()
    {
        _root = NewRepo("root");
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_base, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_base, recursive: true);
    }

    private static string Git(string folder, params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = folder, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, string.Join(' ', args) + ": " + error.Result);
        return output.Trim();
    }

    private static void Configure(string folder)
    {
        Git(folder, "config", "user.email", "test@example.test");
        Git(folder, "config", "user.name", "Test");
        Git(folder, "config", "core.autocrlf", "false");
    }

    private string NewRepo(string name)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_base, name)).FullName;
        Git(folder, "init", "-q", "-b", "wip");
        Configure(folder);
        Write(folder, "a.txt", "one");
        Git(folder, "add", ".");
        Git(folder, "commit", "-q", "-m", "start");
        return folder;
    }

    private static void Write(string folder, string path, string text) => File.WriteAllText(Path.Combine(folder, path), text);

    private string AddSubmodule(string parent, string source, string path)
    {
        Git(parent, "-c", "protocol.file.allow=always", "submodule", "add", "-q", source, path);
        Git(parent, "commit", "-q", "-m", "add " + path);
        var folder = Path.Combine(parent, path);
        Configure(folder);
        Git(folder, "checkout", "-q", "-B", "wip");
        return folder;
    }

    private static string Head(string folder) => Git(folder, "rev-parse", "HEAD");

    private static string Pin(string parent, string path) => Git(parent, "ls-tree", "HEAD", "--", path).Split(' ', '\t')[2];

    private Task<IReadOnlyList<CommitResult>> Commit(params string[] skip) => new GateCommitter(_root).CommitLiteAsync(_root, skip);

    [Fact]
    public async Task UntrackedAndChangedFilesAreCommittedAndACleanTreeIsNot()
    {
        Write(_root, "a.txt", "two");
        Write(_root, "new.txt", "new");

        var results = await Commit();

        Assert.Equal(Head(_root), Assert.Single(results).Sha);
        Assert.Equal("Lite gate: pending changes", Git(_root, "log", "-1", "--format=%s"));
        Assert.Equal(string.Empty, Git(_root, "status", "--porcelain"));
        Assert.Empty(await Commit());
    }

    [Fact]
    public async Task ANestedDirtySubmoduleCommitsFirstAndEachParentPinsTheNewCommit()
    {
        var inner = NewRepo("inner");
        var outer = NewRepo("outer");
        AddSubmodule(outer, inner, "in");
        var sub = AddSubmodule(_root, outer, "sub");
        Git(sub, "-c", "protocol.file.allow=always", "submodule", "update", "-q", "--init");
        var deep = Path.Combine(sub, "in");
        Configure(deep);
        Git(deep, "checkout", "-q", "-B", "wip");
        Write(deep, "a.txt", "deep change");

        var results = await Commit();

        Assert.All(results, r => Assert.True(r.Ok, r.Message));
        Assert.Equal(["sub/in", "sub", "."], results.Where(r => r.Sha is not null).Select(r => r.Repo));
        Assert.Equal(Head(deep), Pin(sub, "in"));
        Assert.Equal(Head(sub), Pin(_root, "sub"));
    }

    [Fact]
    public async Task ASkippedSubmoduleIsNotTouchedAndAStagedPointerIsUnstaged()
    {
        var sub = AddSubmodule(_root, NewRepo("source"), "sub");
        var pin = Pin(_root, "sub");
        Write(sub, "a.txt", "moved");
        Git(sub, "commit", "-q", "-am", "moved");
        Write(sub, "a.txt", "dirty");
        Git(_root, "add", "sub");
        Write(_root, "a.txt", "two");
        var head = Head(sub);

        var results = await Commit("sub");

        Assert.Equal(head, Head(sub));
        Assert.Equal(pin, Pin(_root, "sub"));
        Assert.Contains("sub", string.Join(" ", results.SelectMany(r => r.Notes ?? [])), StringComparison.Ordinal);
    }

    [Fact]
    public async Task APointerTheGateDidNotCommitAloneMakesNoCommit()
    {
        var sub = AddSubmodule(_root, NewRepo("source"), "sub");
        Write(sub, "a.txt", "moved");
        Git(sub, "commit", "-q", "-am", "moved");
        var head = Head(_root);

        await Commit();

        Assert.Equal(head, Head(_root));
    }

    [Theory]
    [InlineData("MERGE_HEAD")]
    [InlineData("CHERRY_PICK_HEAD")]
    [InlineData("REVERT_HEAD")]
    [InlineData("rebase-merge")]
    [InlineData("rebase-apply")]
    public async Task AnOperationInProgressInASubmoduleRefusesBeforeAnyCommit(string marker)
    {
        var sub = AddSubmodule(_root, NewRepo("source"), "sub");
        var gitDir = Git(sub, "rev-parse", "--absolute-git-dir");
        if (marker.StartsWith("rebase", StringComparison.Ordinal))
        {
            Directory.CreateDirectory(Path.Combine(gitDir, marker));
        }
        else
        {
            File.WriteAllText(Path.Combine(gitDir, marker), Head(sub) + "\n");
        }

        Write(_root, "a.txt", "two");
        var head = Head(_root);

        var results = await Commit();

        Assert.False(Assert.Single(results).Ok);
        Assert.Equal(head, Head(_root));
    }

    [Fact]
    public async Task AStagedRemovalOfASkippedSubmoduleRefuses()
    {
        AddSubmodule(_root, NewRepo("source"), "sub");
        Git(_root, "rm", "-q", "--cached", "sub");
        var head = Head(_root);

        var results = await Commit("sub");

        Assert.False(Assert.Single(results).Ok);
        Assert.Equal(head, Head(_root));
    }

    [Fact]
    public async Task APackageCommitHoldsOnlyTheFilesThePackageWrote()
    {
        Write(_root, "staged.txt", "staged");
        Git(_root, "add", "staged.txt");
        Write(_root, "a.txt", "other change");
        Write(_root, "App.csproj", "<Project />");
        Write(_root, "packages.lock.json", "{}");
        var change = new PackageApply(PackageApplyResult.Applied, null, "1.0.0", "2.0.0", ["App.csproj", "packages.lock.json"]);
        var step = new GateStep("update", "dotnet", ["App.slnx"], Kind: GateStepKind.PackageUpdate);

        var sha = await new GateCommitter(_root).CommitPackageAsync(step, "Lib", change);

        Assert.Equal(Head(_root), sha);
        Assert.Equal("Update Lib from 1.0.0 to 2.0.0", Git(_root, "log", "-1", "--format=%s"));
        Assert.Equal("App.csproj\npackages.lock.json", Git(_root, "show", "--name-only", "--format=", "HEAD"));
        Assert.Contains("staged.txt", Git(_root, "diff", "--cached", "--name-only"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARevertThatConflictsIsAborted()
    {
        Write(_root, "a.txt", "two");
        Git(_root, "commit", "-q", "-am", "two");
        var two = Head(_root);
        Write(_root, "a.txt", "three");
        Git(_root, "commit", "-q", "-am", "three");
        var committer = new GateCommitter(_root);

        Assert.NotNull(await committer.RevertAsync(_root, two));
        Assert.Null(await committer.BlockedAsync(_root));
        Assert.Null(await committer.RevertAsync(_root, Head(_root)));
    }

    [Theory]
    [InlineData("hook")]
    [InlineData("dirty")]
    public async Task ARevertThatGitRefusesLeavesTheTreeAsItWas(string why)
    {
        Write(_root, "a.txt", "two");
        Git(_root, "commit", "-q", "-am", "two");
        var head = Head(_root);
        if (why == "hook")
        {
            File.WriteAllText(Path.Combine(_root, ".git", "hooks", "prepare-commit-msg"), "#!/bin/sh\nexit 1\n");
        }
        else
        {
            Write(_root, "a.txt", "edited");
        }

        var error = await new GateCommitter(_root).RevertAsync(_root, head);

        Assert.NotNull(error);
        Assert.Equal(head, Head(_root));
        Assert.Equal(why == "hook" ? "two" : "edited", File.ReadAllText(Path.Combine(_root, "a.txt")));
        Assert.Equal(why == "hook" ? string.Empty : "M a.txt", Git(_root, "status", "--porcelain"));
    }
}

public sealed class GitChangedFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-changed-files-tests", Guid.NewGuid().ToString("N"));

    public GitChangedFilesTests()
    {
        Directory.CreateDirectory(_root);
        Git("init", "-q");
        Git("config", "user.email", "test@example.test");
        Git("config", "user.name", "Test");
        File.WriteAllText(Path.Combine(_root, "a.txt"), "one");
        File.WriteAllText(Path.Combine(_root, "gone.txt"), "two");
        Git("add", ".");
        Git("commit", "-q", "-m", "start");
    }

    public void Dispose()
    {
        foreach (var folder in new[] { _root, _root + "-source" }.Where(Directory.Exists))
        {
            // Git marks its object files read-only on Windows; clear that before deleting.
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(folder, recursive: true);
        }
    }

    private void Git(params string[] args) => GitIn(_root, args);

    private static void GitIn(string folder, params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = folder, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    /// <summary>A second repo added as the submodule "sub" and committed in the superproject.</summary>
    private string AddSubmodule()
    {
        var source = _root + "-source";
        Directory.CreateDirectory(source);
        GitIn(source, "init", "-q");
        GitIn(source, "config", "user.email", "test@example.test");
        GitIn(source, "config", "user.name", "Test");
        File.WriteAllText(Path.Combine(source, "s.txt"), "one");
        GitIn(source, "add", ".");
        GitIn(source, "commit", "-q", "-m", "start");
        Git("-c", "protocol.file.allow=always", "submodule", "add", "-q", source, "sub");
        Git("commit", "-q", "-m", "add sub");
        var sub = Path.Combine(_root, "sub");
        GitIn(sub, "config", "user.email", "test@example.test");
        GitIn(sub, "config", "user.name", "Test");
        return sub;
    }

    [Fact]
    public async Task ASubmoduleCommitThatIsNotPinnedYetIsListedByFile()
    {
        var sub = AddSubmodule();
        File.WriteAllText(Path.Combine(sub, "t.txt"), "new");
        GitIn(sub, "add", ".");
        GitIn(sub, "commit", "-q", "-m", "inside");
        File.WriteAllText(Path.Combine(sub, "u.txt"), "untracked");

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Equal(["sub/t.txt", "sub/u.txt"], changed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task APinOnlyMoveListsTheSubmodulePath()
    {
        var sub = AddSubmodule();
        GitIn(sub, "commit", "-q", "--allow-empty", "-m", "moved");

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Equal(["sub"], changed);
    }

    [Fact]
    public async Task ASubmoduleAddedInTheLastCommitIsComparedWithTheEmptyTree()
    {
        AddSubmodule();

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Contains("sub/s.txt", changed);
    }

    [Fact]
    public async Task AGitlinkWhoseCommitIsMissingIsAnError()
    {
        AddSubmodule();
        Git("update-index", "--cacheinfo", "160000," + new string('1', 40) + ",sub");
        Git("commit", "-q", "-m", "bad pin");
        File.WriteAllText(Path.Combine(_root, "a.txt"), "dirty");

        await Assert.ThrowsAsync<InvalidOperationException>(() => GitChangedFiles.OfAsync(_root, CancellationToken.None));
    }

    [Fact]
    public async Task AnUninitialisedSubmoduleIsSkippedWithAWarning()
    {
        AddSubmodule();
        Git("submodule", "deinit", "-f", "sub");
        var warnings = new List<string>();

        await GitChangedFiles.OfAsync(_root, CancellationToken.None, warnings);

        Assert.Contains("sub", Assert.Single(warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModifiedUntrackedAndDeletedFilesAreListed()
    {
        File.WriteAllText(Path.Combine(_root, "a.txt"), "changed");
        File.WriteAllText(Path.Combine(_root, "new.txt"), "fresh");
        File.Delete(Path.Combine(_root, "gone.txt"));

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Contains("a.txt", changed);
        Assert.Contains("new.txt", changed);
        Assert.Contains("gone.txt", changed);
    }

    [Fact]
    public async Task ANonAsciiNameIsListedAsItIs()
    {
        File.WriteAllText(Path.Combine(_root, "é.cs"), "x");

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Contains("é.cs", changed);
    }

    [Theory]
    [InlineData("{ \"gateCommands\": [\"dotnet list App.sln package --outdated\", \"pip list --outdated\"] }")]
    [InlineData("{ \"packageUpdates\": false, \"gateCommands\": [\"dotnet list App.sln package --outdated\", \"pip list --outdated\"] }")]
    public async Task OnlyTheDotnetOutdatedCommandIsMetByTheUpdateStep(string rules)
    {
        File.WriteAllText(Path.Combine(_root, "App.sln"), string.Empty);
        Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));
        File.WriteAllText(Path.Combine(_root, ".aidevhelpers", "repo-rules.json"), rules);

        using var reply = System.Text.Json.JsonDocument.Parse(await GateTools.GatePlan(_root));

        var missing = reply.RootElement.GetProperty("missingRequiredCommands").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Equal(["pip list --outdated"], missing);
    }

    [Theory]
    [InlineData("full", "echo \"full marker\"")]
    [InlineData("lite", "echo \"lite marker\"")]
    public async Task EachModeReadsItsOwnBlockAndShowsTheQuotedCommand(string mode, string expected)
    {
        var reference = Path.Combine(_root, ".claude", "reference");
        Directory.CreateDirectory(reference);
        File.WriteAllText(Path.Combine(reference, "full-gate.md"), "```gate\necho \"full marker\"\n```\n");
        File.WriteAllText(Path.Combine(reference, "lite-gate.md"), "```lite\necho \"lite marker\"\n```\n");

        using var reply = System.Text.Json.JsonDocument.Parse(await GateTools.GatePlan(_root, mode));

        var command = Assert.Single(reply.RootElement.GetProperty("steps").EnumerateArray()).GetProperty("command").GetString();
        Assert.Equal(expected, command);
    }

    [Theory]
    [InlineData("lint_check")]
    [InlineData("resx_check")]
    [InlineData("localization_sync_check")]
    [InlineData("project_audit")]
    [InlineData("test_affected")]
    [InlineData("string_scan")]
    public async Task TheRealToolRunnerRunsEachTool(string tool)
    {
        var argument = tool == "string_scan" ? "path=" + _root : "root=" + _root;
        var step = new AiDevHelpers.Helpers.GateHelper.GateStep(tool, tool, [argument], Kind: AiDevHelpers.Helpers.GateHelper.GateStepKind.Tool);
        WriteRepoSetup();

        var reply = await new GateToolRunner().RunAsync(step, _root);

        Assert.True(AiDevHelpers.Helpers.GateHelper.ToolStepVerdict.Passed(tool, reply), reply);
    }

    [Fact]
    public async Task RunTestsFailsForAProjectThatCannotBeTested()
    {
        var step = new AiDevHelpers.Helpers.GateHelper.GateStep("run_tests", "run_tests", ["project=missing.csproj"], Kind: AiDevHelpers.Helpers.GateHelper.GateStepKind.Tool);

        var reply = await new GateToolRunner().RunAsync(step, _root);

        Assert.False(AiDevHelpers.Helpers.GateHelper.ToolStepVerdict.Passed("run_tests", reply), reply);
    }

    [Fact]
    public async Task GateRunRunsLiteToolStepsAndTheAffectedTestsProvider()
    {
        var reference = Path.Combine(_root, ".claude", "reference");
        Directory.CreateDirectory(reference);
        File.WriteAllText(Path.Combine(reference, "lite-gate.md"), "```lite\ntool: lint_check root={root}\nforeach test-project echo {project}\n```\n");
        WriteRepoSetup();
        WriteProject("lib/Lib.csproj", string.Empty);
        WriteProject("t/T.Tests.csproj", "<ProjectReference Include=\"..\\lib\\Lib.csproj\" />");
        File.WriteAllText(Path.Combine(_root, "lib", "A.cs"), "class A { }");

        using var reply = System.Text.Json.JsonDocument.Parse(await GateTools.GateRun(_root, "lite"));

        Assert.True(reply.RootElement.GetProperty("ok").GetBoolean(), reply.RootElement.ToString());
        var commands = reply.RootElement.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("command").GetString()!).ToList();
        Assert.Contains(commands, c => c.StartsWith("lint_check", StringComparison.Ordinal));
        Assert.Contains("echo t/T.Tests.csproj", commands);
    }

    private void WriteRepoSetup()
    {
        File.WriteAllText(Path.Combine(_root, ".editorconfig"), "root = true\n");
        Directory.CreateDirectory(Path.Combine(_root, ".aidevhelpers"));
        File.WriteAllText(Path.Combine(_root, ".aidevhelpers", "project-standards.json"), "{\"baseFramework\":\"net10.0\"}");
    }

    private void WriteProject(string path, string items)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup>" + items + "</ItemGroup></Project>");
    }

    [Fact]
    public async Task CleanTreeComparesWithThePreviousCommit()
    {
        // With a clean tree and a previous commit, the base is HEAD~1, so only the last commit's files are listed.
        File.WriteAllText(Path.Combine(_root, "b.txt"), "three");
        Git("add", ".");
        Git("commit", "-q", "-m", "second");

        var changed = await GitChangedFiles.OfAsync(_root, CancellationToken.None);

        Assert.Equal(["b.txt"], changed);
    }
}
