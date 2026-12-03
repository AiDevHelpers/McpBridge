using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class CodeIndexTests
{
    private const string RingAuth = """
        namespace Fixture.Auth;

        /// <summary>Doc text zanzibar must not be indexed before the scanner exists.</summary>
        public class RingAuthenticator
        {
            private const string Token = "hunter2-literal";

            public bool Validate(string ring, int attempts = 3) => ring.Length > attempts;

            public string Name { get; set; } = "";
        }

        public interface IRingStore { }

        public enum RingState { Open, Closed }
        """;

    private const string Invoice = """
        namespace Fixture.Billing
        {
            public class Invoice
            {
                public decimal Total() => 0;

                public class Line { }
            }
        }
        """;

    private static (FixtureSolution Fixture, string Sln) Build(string name = "Video.sln")
    {
        var fixture = new FixtureSolution();
        fixture.WriteProject("src/App/App.csproj");
        fixture.Write("src/App/Auth/RingAuthenticator.cs", RingAuth);
        fixture.Write("src/App/Billing/Invoice.cs", Invoice);
        fixture.Write("src/App/obj/Generated.cs", "namespace Fixture.Obj { public class ObjGenerated { } }");
        fixture.Write("src/App/bin/Debug/Skipped.cs", "namespace Fixture.Bin { public class BinSkipped { } }");
        return (fixture, fixture.WriteSln(name, "src/App/App.csproj"));
    }

    [Fact]
    public void QueryByNameReturnsRankedSymbolsWithCompleteness()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var result = index.Query(sln, "ring auth", 10);

        Assert.Equal("RingAuthenticator", result.Hits[0].Name);
        Assert.Equal("T:Fixture.Auth.RingAuthenticator", result.Hits[0].Key);
        Assert.True(result.Hits[0].KeyExact);
        Assert.Equal(IndexLayer.L2, result.Completeness.Layer);
        Assert.Equal(2, result.Completeness.FilesTotal);
        Assert.Equal(2, result.Completeness.FilesIndexed);
    }

    [Fact]
    public void MembersAndNestedTypesAreIndexedWithKeys()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var validate = index.Query(sln, "validate", 5).Hits.Single(h => h.Name == "Validate");
        var line = index.Query(sln, "line", 5).Hits.Single(h => h.Name == "Line");
        var total = index.Query(sln, "total", 5).Hits.Single(h => h.Name == "Total");

        Assert.Equal("method", validate.Kind);
        Assert.Equal("M:Fixture.Auth.RingAuthenticator.Validate(string,int)", validate.Key);
        Assert.False(validate.KeyExact);
        Assert.Equal("bool Validate(string ring, int attempts)", validate.Signature);
        Assert.Equal("T:Fixture.Billing.Invoice.Line", line.Key);
        Assert.Equal("M:Fixture.Billing.Invoice.Total", total.Key);
        Assert.True(total.KeyExact);
    }

    [Fact]
    public void SecretLookingLiteralsAreNotIndexedButOrdinaryDocCommentsAre()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        Assert.Empty(index.Query(sln, "hunter2", 10).Hits);
        Assert.Equal("RingAuthenticator", index.Query(sln, "zanzibar", 10).Hits.Single().Name);
    }

    [Fact]
    public void BinAndObjFoldersAreSkipped()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        Assert.Empty(index.Query(sln, "ObjGenerated", 10).Hits);
        Assert.Empty(index.Query(sln, "BinSkipped", 10).Hits);
    }

    [Fact]
    public void SecondRunSkipsUnchangedFilesAndReparsesChangedOnes()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);

        var first = index.IndexSolution(sln);
        var second = index.IndexSolution(sln);
        fixture.Write("src/App/Billing/Invoice.cs", Invoice.Replace("Invoice", "Receipt"));
        var third = index.IndexSolution(sln);

        Assert.Equal(2, first.FilesParsed);
        Assert.Equal(0, second.FilesParsed);
        Assert.Equal(2, second.FilesSkipped);
        Assert.Equal(1, third.FilesParsed);
        Assert.DoesNotContain(index.Query(sln, "invoice", 10).Hits, h => h.Name == "Invoice");
        Assert.Equal("Receipt", index.Query(sln, "receipt", 10).Hits[0].Name);
    }

    [Fact]
    public void QueriesAreScopedToTheSolution()
    {
        using var fixture = new FixtureSolution();
        fixture.WriteProject("a/A.csproj");
        fixture.WriteProject("b/B.csproj");
        fixture.Write("a/Alpha.cs", "namespace N { public class AlphaThing { } }");
        fixture.Write("b/Beta.cs", "namespace N { public class BetaThing { } }");
        var slnA = fixture.WriteSln("A.sln", "a/A.csproj");
        var slnB = fixture.WriteSln("B.sln", "b/B.csproj");
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(slnA);
        index.IndexSolution(slnB);

        Assert.Equal("AlphaThing", index.Query(slnA, "thing", 10).Hits.Single().Name);
        Assert.Equal("BetaThing", index.Query(slnB, "thing", 10).Hits.Single().Name);
    }

    [Fact]
    public void SlnxSolutionsAreRead()
    {
        using var fixture = new FixtureSolution();
        fixture.WriteProject("src/App.csproj");
        fixture.Write("src/Gamma.cs", "namespace N { public class GammaThing { } }");
        var slnx = fixture.WriteSlnx("Modern.slnx", "src/App.csproj");
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(slnx);

        Assert.Equal("GammaThing", index.Query(slnx, "gamma", 10).Hits.Single().Name);
    }

    [Fact]
    public void PartialIndexReportsL0AndAnswersWhatItHas()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln, maxFiles: 1);

        var result = index.Query(sln, "invoice", 10);

        Assert.Equal(IndexLayer.L0, result.Completeness.Layer);
        Assert.Equal(1, result.Completeness.FilesIndexed);
        Assert.Equal(2, result.Completeness.FilesTotal);
    }

    [Fact]
    public void QueryOfUnknownSolutionReportsNothingIndexed()
    {
        using var fixture = new FixtureSolution();
        using var index = CodeIndex.Open(fixture.DbPath);

        var result = index.Query(Path.Combine(fixture.Root, "Nope.sln"), "anything", 10);

        Assert.Empty(result.Hits);
        Assert.Equal(IndexLayer.None, result.Completeness.Layer);
    }
}
