using AiDevHelpers.OpenSolution;
using Xunit;

namespace AiDevHelpers.OpenSolution.Tests;

public sealed class OpenSolutionArgsTests
{
    [Fact]
    public void A_solution_and_an_edition_are_parsed()
    {
        var parsed = OpenSolutionArgs.Parse(["App.sln", "insiders"]);

        Assert.True(parsed.Ok);
        Assert.Equal("Insiders", parsed.Edition);
        Assert.EndsWith("App.sln", parsed.Solution);
    }

    [Fact]
    public void A_missing_edition_is_refused()
    {
        Assert.False(OpenSolutionArgs.Parse(["App.sln"]).Ok);
    }

    [Fact]
    public void An_unknown_edition_is_refused()
    {
        Assert.False(OpenSolutionArgs.Parse(["App.sln", "Enterprise"]).Ok);
    }
}
