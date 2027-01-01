using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

// A child plan names its master and dependencies; the master lists the child. Every load checks that the two agree.
public sealed class PlanMasterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "plan-master-" + Guid.NewGuid().ToString("N"));

    public PlanMasterTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "docs", "plans"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Write(string name, string text) =>
        File.WriteAllText(Path.Combine(_root, "docs", "plans", name + ".md"), text);

    private const string Master = """
        # Master
        State: approved

        ## Units

        Child: alpha
        Child: beta; Depends on: alpha, gamma

        ### Unit 1: Alpha
        Status: pending
        """;

    [Fact]
    public void APlanWithNoMasterLoadsAsBefore()
    {
        Write("solo", "# Solo\nState: approved\n\n## Units\n\n### Unit 1: One\nStatus: pending\n");

        Assert.Null(PlanMaster.Check(_root, "solo", File.ReadAllText(Path.Combine(_root, "docs", "plans", "solo.md"))));
    }

    [Fact]
    public void AChildListedByItsMasterWithTheSameDependenciesLoads()
    {
        Write("master", Master);
        const string child = "# Alpha\nMaster: master\nState: approved\n\n## Units\n\n### Unit 1: One\nStatus: pending\n";

        Assert.Null(PlanMaster.Check(_root, "alpha", child));
    }

    [Fact]
    public void AChildWithDependenciesMatchingTheMasterLoads()
    {
        Write("master", Master);
        const string child = "# Beta\nMaster: master\nDepends on: gamma, alpha\nState: approved\n\n## Units\n\n### Unit 1: One\nStatus: pending\n";

        Assert.Null(PlanMaster.Check(_root, "beta", child));
    }

    [Fact]
    public void AChildTheMasterDoesNotListIsRefused()
    {
        Write("master", Master);
        const string child = "# Delta\nMaster: master\nState: approved\n\n## Units\n\n### Unit 1: One\nStatus: pending\n";

        var error = PlanMaster.Check(_root, "delta", child);

        Assert.NotNull(error);
        Assert.Contains("does not list 'delta'", error);
    }

    [Fact]
    public void AMissingMasterIsRefused()
    {
        const string child = "# Alpha\nMaster: nowhere\nState: approved\n\n## Units\n\n### Unit 1: One\nStatus: pending\n";

        var error = PlanMaster.Check(_root, "alpha", child);

        Assert.NotNull(error);
        Assert.Contains("nowhere", error);
    }

    [Fact]
    public void ADependencyTheMasterDoesNotListIsRefused()
    {
        Write("master", Master);
        const string child = "# Alpha\nMaster: master\nDepends on: delta\nState: approved\n\n## Units\n\n### Unit 1: One\nStatus: pending\n";

        var error = PlanMaster.Check(_root, "alpha", child);

        Assert.NotNull(error);
        Assert.Contains("depends on [delta]", error);
    }

    [Fact]
    public void ADependsOnLineInAUnitBodyIsNotALink()
    {
        Write("master", Master);
        const string child = "# Alpha\nMaster: master\nState: approved\n\n## Units\n\n### Unit 1: One\nStatus: pending\n\nDepends on: delta\n";

        Assert.Null(PlanMaster.Check(_root, "alpha", child));
    }

    [Fact]
    public void APlanThatNamesItselfIsRefused()
    {
        const string self = "# Loop\nMaster: loop\nState: approved\n\n## Units\n\n### Unit 1: One\nStatus: pending\n";

        Assert.NotNull(PlanMaster.Check(_root, "loop", self));
    }
}
