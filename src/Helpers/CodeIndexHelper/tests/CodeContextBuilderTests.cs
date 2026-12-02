using System.Text.Json;
using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class CodeContextBuilderTests
{
    private const string RingAuth = """
        namespace Forensics.Auth;

        /// <summary>Checks a ring token before a camera feed opens.</summary>
        public class RingAuthenticator
        {
            public bool Validate(string ring) => ring.Length > 3;

            public string Name { get; set; } = "";

            public void Revoke() { }
        }
        """;

    private static (FixtureSolution Fixture, string Sln, CodeIndex Index) Build()
    {
        var fixture = new FixtureSolution();
        fixture.WriteProject("vf/VideoForensics.csproj");
        fixture.Write("vf/Auth/RingAuthenticator.cs", RingAuth);
        fixture.Write("vf/Billing/Invoice.cs", "namespace Forensics.Billing { public class Invoice { public decimal Total() => 0; } }");
        fixture.Write("vf/Camera.cs", "namespace Forensics { public class Camera { public string Fail() => \"Ring authentication failed for this camera.\"; } }");
        var sln = fixture.WriteSln("VideoForensics.sln", "vf/VideoForensics.csproj");
        var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);
        return (fixture, sln, index);
    }

    [Fact]
    public void ExampleTaskReturnsSeedsAndLinkedCode()
    {
        var (fixture, sln, index) = Build();
        using var _ = fixture;
        using var __ = index;

        var pack = CodeContextBuilder.Build(index, sln, "fix the ring auth in videoforensics", 2000);

        var seed = pack.Entries.First(e => e.Name == "RingAuthenticator");
        Assert.Contains(seed.Why, w => w.StartsWith("seed", StringComparison.OrdinalIgnoreCase));
        var member = pack.Entries.First(e => e.Name == "Validate");
        Assert.Contains(member.Why, w => w.Contains("RingAuthenticator"));
        Assert.True(member.Score < seed.Score);
        Assert.Equal(IndexLayer.L1, pack.Completeness.Layer);
    }

    [Fact]
    public void LiteralSeedLinksToTheDeclarationAboveIt()
    {
        var (fixture, sln, index) = Build();
        using var _ = fixture;
        using var __ = index;

        var pack = CodeContextBuilder.Build(index, sln, "authentication failed", 2000);

        Assert.Contains(pack.Entries, e => e.Kind == "literal");
        var declaration = pack.Entries.First(e => e.Name == "Fail");
        Assert.Contains(declaration.Why, w => w.Contains("literal", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(60)]
    [InlineData(150)]
    [InlineData(400)]
    public void BudgetIsRespected(int budget)
    {
        var (fixture, sln, index) = Build();
        using var _ = fixture;
        using var __ = index;

        var pack = CodeContextBuilder.Build(index, sln, "ring auth", budget);

        Assert.True(pack.UsedTokens <= budget, $"used {pack.UsedTokens} of {budget}");
        var actual = pack.Entries.Sum(e => JsonSerializer.Serialize(e).Length / 4 + 1);
        Assert.True(actual <= budget + pack.Entries.Count, "entry sizes add up past the budget");
    }

    [Fact]
    public void SmallBudgetDropsLowerRankedEntriesAndSaysSo()
    {
        var (fixture, sln, index) = Build();
        using var _ = fixture;
        using var __ = index;

        var full = CodeContextBuilder.Build(index, sln, "ring auth", 4000);
        var small = CodeContextBuilder.Build(index, sln, "ring auth", 120);

        Assert.False(full.Truncated);
        Assert.True(small.Truncated);
        Assert.True(small.Entries.Count < full.Entries.Count);
        Assert.Equal(full.Entries[0].Key, small.Entries.FirstOrDefault()?.Key ?? full.Entries[0].Key);
    }

    [Fact]
    public void EntriesAreRankedHighestFirstWithRelativePaths()
    {
        var (fixture, sln, index) = Build();
        using var _ = fixture;
        using var __ = index;

        var pack = CodeContextBuilder.Build(index, sln, "ring auth", 4000);

        Assert.Equal(pack.Entries.OrderByDescending(e => e.Score).Select(e => e.Key), pack.Entries.Select(e => e.Key));
        Assert.All(pack.Entries, e => Assert.False(Path.IsPathRooted(e.FilePath), e.FilePath));
    }

    [Fact]
    public void QueryWithNoMatchReturnsEmptyPackWithCompleteness()
    {
        var (fixture, sln, index) = Build();
        using var _ = fixture;
        using var __ = index;

        var pack = CodeContextBuilder.Build(index, sln, "zzzznomatch", 2000);

        Assert.Empty(pack.Entries);
        Assert.Equal(2000, pack.BudgetTokens);
        Assert.Equal(IndexLayer.L1, pack.Completeness.Layer);
    }

    [Fact]
    public void GetSymbolReturnsTheSymbolAndItsMembers()
    {
        var (fixture, sln, index) = Build();
        using var _ = fixture;
        using var __ = index;

        var detail = CodeContextBuilder.GetSymbol(index, sln, "T:Forensics.Auth.RingAuthenticator");

        Assert.NotNull(detail);
        Assert.Equal("RingAuthenticator", detail.Symbol.Name);
        Assert.Equal(["Name", "Revoke", "Validate"], detail.Members.Select(m => m.Name).Order().ToArray());
        Assert.Contains(detail.Symbol.Why, w => w.Contains("requested", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GetSymbolOfUnknownKeyIsNull()
    {
        var (fixture, sln, index) = Build();
        using var _ = fixture;
        using var __ = index;

        Assert.Null(CodeContextBuilder.GetSymbol(index, sln, "T:Nope.Missing"));
    }
}
