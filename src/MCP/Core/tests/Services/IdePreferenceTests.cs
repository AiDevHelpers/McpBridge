using AiDevHelpers.IdeHelpers.Core;
using AiDevHelpers.MCP.Core.Services;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests;

/// <summary>
/// The preferred IDE only breaks a tie. An explicit ide or instancePid, or a solutionPath (the router breaks that tie itself), decides first.
/// </summary>
public sealed class IdePreferenceTests
{
    private static VsInstance Instance(string ide, int pid = 1, string? solution = null) =>
        new(pid, $"pipe-{pid}", solution, DateTime.UtcNow, ide, []);

    private static readonly IReadOnlyList<VsInstance> BothIdes = [Instance("VisualStudio", 1), Instance("VsCode", 2)];

    [Fact]
    public void NoSolution_TwoIdesRunning_PreferredBreaksTheTie()
    {
        Assert.Equal("VsCode", IdePreference.Resolve(null, null, null, BothIdes, "VsCode"));
        Assert.Equal("VisualStudio", IdePreference.Resolve(null, null, "", BothIdes, "VisualStudio"));
    }

    [Fact]
    public void PreferredName_IsMatchedIgnoringCase_AndReturnedInTheCanonicalForm()
    {
        Assert.Equal("VsCode", IdePreference.Resolve(null, null, null, BothIdes, "vscode"));
    }

    [Fact]
    public void ExplicitIde_Wins()
    {
        Assert.Equal("VisualStudio", IdePreference.Resolve("VisualStudio", null, null, BothIdes, "VsCode"));
    }

    [Fact]
    public void ExplicitPid_Wins_SoNoIdeIsAdded()
    {
        Assert.Null(IdePreference.Resolve(null, 1, null, BothIdes, "VsCode"));
    }

    [Fact]
    public void SolutionPath_LeavesTheTieToTheRouter()
    {
        Assert.Null(IdePreference.Resolve(null, null, "C:\\s.sln", BothIdes, "VsCode"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("dotnet")]
    [InlineData("Rider")]
    public void NoUsablePreference_LeavesTheRouterDefault(string? preferred)
    {
        Assert.Null(IdePreference.Resolve(null, null, null, BothIdes, preferred));
    }

    [Fact]
    public void OnlyOneIdeRunning_NoTieToBreak()
    {
        IReadOnlyList<VsInstance> onlyVs = [Instance("VisualStudio", 1), Instance("VisualStudio", 3)];

        Assert.Null(IdePreference.Resolve(null, null, null, onlyVs, "VsCode"));
    }

    [Fact]
    public void PreferredIdeNotRunning_IsNotForced()
    {
        IReadOnlyList<VsInstance> twoVs = [Instance("VisualStudio", 1), Instance("VisualStudio", 3)];

        Assert.Null(IdePreference.Resolve(null, null, null, twoVs, "VsCode"));
        Assert.Null(IdePreference.Resolve(null, null, null, [], "VsCode"));
    }

    [Fact]
    public async Task Bridge_AppliesThePreferenceBeforeCallingTheRouter()
    {
        List<string?> sentIde = [];
        IdeInstanceBridge bridge = new(() => BothIdes, () => "VsCode", (_, _, _, _, ide, _, _) =>
        {
            sentIde.Add(ide);
            return Task.FromResult("{\"ok\":true}");
        });

        await bridge.CallRawAsync("health", new { }, null, CancellationToken.None);
        await bridge.CallRawAsync("health", new { }, null, CancellationToken.None, ide: "VisualStudio");
        await bridge.CallRawAsync("health", new { }, null, CancellationToken.None, instancePid: 1);

        Assert.Equal(["VsCode", "VisualStudio", null], sentIde);
    }
}
