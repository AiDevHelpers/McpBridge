using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class BaselineRetrieverTests
{
    [Fact]
    public void RanksPathsByMatchingWords()
    {
        var retriever = new BaselineRetriever(["src/Auth/RingAuthenticator.cs", "src/Video/Player.cs", "docs/readme.md"]);

        var result = retriever.Search("fix ring auth", 2);

        Assert.Equal("src/Auth/RingAuthenticator.cs", Assert.Single(result));
    }

    [Fact]
    public void StopWordsAloneMatchNothing()
    {
        var retriever = new BaselineRetriever(["src/FixTheAdd.cs"]);

        Assert.Empty(retriever.Search("fix the add", 5));
    }

    [Fact]
    public void RespectsKAndBreaksTiesByPath()
    {
        var retriever = new BaselineRetriever(["c/ring.cs", "a/ring.cs", "b/ring.cs"]);

        var result = retriever.Search("ring", 2);

        Assert.Equal(["a/ring.cs", "b/ring.cs"], result);
    }

    [Fact]
    public void CamelCaseWordsMatch()
    {
        var retriever = new BaselineRetriever(["src/VideoForensics.cs", "src/Other.cs"]);

        Assert.Equal("src/VideoForensics.cs", Assert.Single(retriever.Search("forensics", 1)));
    }
}
