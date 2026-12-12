using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class SymbolKeySourceTests
{
    private const string Auth = """
        namespace Fixture.Auth;

        public class RingAuthenticator
        {
            public bool Validate(string ring, int attempts = 3) => ring.Length > attempts;
        }
        """;

    private const string Other = "namespace Fixture.Other { public class OtherThing { } }";

    private sealed class FakeSource(Func<string, IReadOnlyList<SymbolKeyHint>?> answer) : ISymbolKeySource
    {
        public List<string> Asked { get; } = [];

        public IReadOnlyList<SymbolKeyHint>? GetKeys(string solutionPath, string filePath)
        {
            Asked.Add(Path.GetFileName(filePath));
            return answer(filePath);
        }
    }

    private static (FixtureSolution Fixture, string Sln) Build()
    {
        var fixture = new FixtureSolution();
        fixture.WriteProject("src/App/App.csproj");
        fixture.Write("src/App/Auth.cs", Auth);
        fixture.Write("src/App/Other.cs", Other);
        return (fixture, fixture.WriteSln("App.sln", "src/App/App.csproj"));
    }

    [Fact]
    public void BridgeKeysReplaceSyntaxKeysAndMarkThemExact()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        var source = new FakeSource(file => Path.GetFileName(file) == "Auth.cs"
            ? [new SymbolKeyHint("M:Fixture.Auth.RingAuthenticator.Validate(System.String,System.Int32)", "Validate", 5)]
            : []);

        var run = index.IndexSolution(sln, keySource: source);

        var validate = index.Query(sln, "validate", 5).Hits.Single(h => h.Name == "Validate");
        Assert.Equal("M:Fixture.Auth.RingAuthenticator.Validate(System.String,System.Int32)", validate.Key);
        Assert.True(validate.KeyExact);
        Assert.Equal("T:Fixture.Auth.RingAuthenticator", index.Query(sln, "ring authenticator", 5).Hits.First(h => h.Kind == "class").Key);
        Assert.Equal(2, run.FilesWithBridgeKeys);
    }

    [Fact]
    public void ASourceThatCannotAnswerLeavesSyntaxKeys()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);

        var run = index.IndexSolution(sln, keySource: new FakeSource(_ => null));

        var validate = index.Query(sln, "validate", 5).Hits.Single(h => h.Name == "Validate");
        Assert.Equal("M:Fixture.Auth.RingAuthenticator.Validate(string,int)", validate.Key);
        Assert.False(validate.KeyExact);
        Assert.Equal(0, run.FilesWithBridgeKeys);
        Assert.Equal(2, run.FilesParsed);
    }

    [Fact]
    public void ASourceThatThrowsIsAskedOnceAndIndexingContinues()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        var source = new FakeSource(_ => throw new IOException("the bridge went away"));

        var run = index.IndexSolution(sln, keySource: source);

        Assert.Single(source.Asked);
        Assert.Equal(2, run.FilesParsed);
        Assert.Equal(0, run.FilesWithBridgeKeys);
        Assert.NotEmpty(index.Query(sln, "other thing", 5).Hits);
    }

    [Fact]
    public void HintsOnlyApplyWhereNameAndLineMatch()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        var source = new FakeSource(_ => [new SymbolKeyHint("M:Wrong.Place.Validate", "Validate", 99)]);

        index.IndexSolution(sln, keySource: source);

        Assert.Equal("M:Fixture.Auth.RingAuthenticator.Validate(string,int)", index.Query(sln, "validate", 5).Hits.Single(h => h.Name == "Validate").Key);
    }
}
