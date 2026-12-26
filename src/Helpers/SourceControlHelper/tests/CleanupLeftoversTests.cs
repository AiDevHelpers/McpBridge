using Xunit;

namespace AiDevHelpers.Helpers.SourceControlHelper.Tests;

/// <summary>Leftover submodule branches: a branch counts as left behind only when origin lists its head ref exactly.</summary>
public sealed class CleanupLeftoversTests
{
    [Fact]
    public void OriginListingTheBranchIsALeftover()
    {
        Assert.True(CleanupLeftovers.HasRemoteBranch("0d373a41\trefs/heads/fix/x\n", "fix/x"));
    }

    [Fact]
    public void AnotherBranchWithSamePrefixIsNotALeftover()
    {
        Assert.False(CleanupLeftovers.HasRemoteBranch("0d373a41\trefs/heads/fix/xy\n", "fix/x"));
    }

    [Fact]
    public void EmptyListingHasNoLeftover()
    {
        Assert.False(CleanupLeftovers.HasRemoteBranch("", "fix/x"));
    }
}
