using AiDevHelpers.Helpers.GateHelper;
using Xunit;

namespace AiDevHelpers.Helpers.GateHelper.Tests;

public sealed class GateProtectedPlanTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gate-protected-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Repo(string superHead, string subHead)
    {
        Write(".git/HEAD", superHead);
        Write(".gitmodules", "[submodule \"external/Plugins\"]\n\tpath = external/Plugins\n\turl = https://example.test/plugins.git\n");
        // A submodule's .git is a file that points at its git folder.
        Write("external/Plugins/.git", "gitdir: ../../.git/modules/Plugins\n");
        Write(".git/modules/Plugins/HEAD", subHead);
        Write("Root.sln", string.Empty);
        Write("external/Plugins/Plugins.sln", string.Empty);
    }

    private static string On(string branch) => "ref: refs/heads/" + branch + "\n";

    private const string Detached = "0123456789012345678901234567890123456789\n";

    private IReadOnlyList<GateStep> Updates(List<string>? warnings = null) =>
        GatePlanner.Plan(_root, warnings).Where(s => s.Kind is GateStepKind.PackageUpdate or GateStepKind.VerifyAfterUpdate).ToList();

    [Theory]
    [InlineData("ref: refs/heads/dev\n")]
    [InlineData("ref: refs/heads/main\n")]
    [InlineData("ref: refs/heads/release/1.2\n")]
    [InlineData(Detached)]
    public void AProtectedSuperprojectPlansNoUpdateAnywhereAndSaysSo(string head)
    {
        Repo(head, On("feature/x"));
        Write(".aidevhelpers/repo-rules.json", "{ \"protectedBranches\": [\"release/*\"] }");
        var warnings = new List<string>();

        Assert.Empty(Updates(warnings));
        Assert.Contains(warnings, w => w.Contains("protected", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AWorkBranchPlansAnUpdateForEachRepo()
    {
        Repo(On("feature/x"), On("wip"));

        Assert.Equal(2, Updates().Count);
    }

    [Theory]
    [InlineData("ref: refs/heads/dev\n")]
    [InlineData("ref: refs/heads/release/1.2\n")]
    [InlineData(Detached)]
    public void AProtectedSubmoduleGetsNoUpdateButKeepsItsChecks(string head)
    {
        Repo(On("feature/x"), head);
        Write(".aidevhelpers/repo-rules.json", "{ \"protectedBranches\": [\"release/*\"] }");
        var warnings = new List<string>();

        var steps = GatePlanner.Plan(_root, warnings);

        Assert.Null(Assert.Single(steps, s => s.Kind == GateStepKind.PackageUpdate).WorkingDirectory);
        Assert.Contains(steps, s => s.Name == "external/Plugins: dotnet build");
        Assert.Contains(warnings, w => w.Contains("external/Plugins", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheLitePlanIgnoresAnExcludedSubmodule(bool excluded)
    {
        Repo(On("feature/x"), On("wip"));
        Write("external/Plugins/P.csproj", "<Project />");
        Write("external/Plugins/P.cs", string.Empty);
        Write(".claude/reference/lite-gate.md", "```lite\nif changed external/**: echo fired\ntool: lint_check root={root}\n```\n");
        if (excluded)
        {
            Write(".aidevhelpers/repo-rules.json", "{ \"gateExcludeSubmodules\": [\"external/Plugins\"] }");
        }

        var names = LitePlanner.Plan(_root, ["external/Plugins/P.cs"]).Select(s => s.Name).ToList();

        Assert.Equal(!excluded, names.Contains("echo fired"));
        Assert.Contains(names, n => n.StartsWith("lint_check", StringComparison.Ordinal));
    }

    [Fact]
    public void TheLitePlanSkipsTheUpdateOnAProtectedBranch()
    {
        Repo(On("main"), On("feature/x"));

        var steps = LitePlanner.Plan(_root, []);

        Assert.DoesNotContain(steps, s => s.Kind is GateStepKind.PackageUpdate or GateStepKind.VerifyAfterUpdate);
    }
}
