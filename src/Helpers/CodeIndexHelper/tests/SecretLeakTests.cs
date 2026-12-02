using System.Text.Json;
using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

/// <summary>Seeded secrets must never reach the database, a query response or the findings list.</summary>
public sealed class SecretLeakTests
{
    private static string SeededSource()
    {
        var microsoftFields = string.Concat(Seeds.Microsoft.Select((s, i) => $"    public const string Ms{i} = \"{s}\";\n"));
        return $$"""
            namespace Fixture;

            /// <summary>Rotates the key {{Seeds.EntropyToken}} every day. Second sentence.</summary>
            public class KeyHolder
            {
                private const string Password = "{{Seeds.Password}}";
                public string Tag = "{{Seeds.ApiKey}}";
                public string Pem = "-----BEGIN RSA PRIVATE KEY-----{{Seeds.PemBody}}";
                public string Conn = "Server=db;User=app;Password={{Seeds.ConnectionPassword}};";
                public string Opaque = "{{Seeds.EntropyToken}}";
                public string Safe = "Ring authentication failed for this camera.";
            {{microsoftFields}}}
            """;
    }

    private static (FixtureSolution Fixture, string Sln) Build()
    {
        var fixture = new FixtureSolution();
        fixture.WriteProject("src/App/App.csproj");
        fixture.Write("src/App/KeyHolder.cs", SeededSource());
        fixture.Write(
            "src/App/appsettings.json",
            $$"""{ "Auth": { "Ring": { "Mode": "strict", "ClientSecret": "{{Seeds.Password}}", "Other": "{{Seeds.Microsoft[0]}}" } } }""");
        return (fixture, fixture.WriteSln("App.sln", "src/App/App.csproj"));
    }

    private static void AssertNoSeed(string text, string where)
    {
        foreach (var seed in Seeds.All)
            Assert.False(text.Contains(seed, StringComparison.OrdinalIgnoreCase), $"seed of {seed.Length} chars leaked into {where}");
    }

    private static string ReadDatabaseFiles(string dbPath) =>
        string.Concat(Directory.GetFiles(Path.GetDirectoryName(dbPath)!, Path.GetFileName(dbPath) + "*").Select(f =>
        {
            using var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
            return reader.ReadToEnd();
        }));

    [Fact]
    public void NoSeededSecretReachesTheDatabaseFiles()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using (var index = CodeIndex.Open(fixture.DbPath))
        {
            index.IndexSolution(sln);
            var whileOpen = ReadDatabaseFiles(fixture.DbPath);
            Assert.Contains("authentication", whileOpen, StringComparison.OrdinalIgnoreCase); // the reader does see index content
            AssertNoSeed(whileOpen, "the database or its WAL while open");
        }

        AssertNoSeed(ReadDatabaseFiles(fixture.DbPath), "the database after close");
    }

    [Fact]
    public void NoSeededSecretReachesAnyResponse()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var queries = new[] { "password", "api key", "ring", "auth", "secret", "token", "connection", "rotates", "client secret", "key holder", "private key", "opaque", "tag", "safe", "strict", "kj8sl2", "sup3rs3cretvalue9", "ms0" };
        foreach (var query in queries)
            AssertNoSeed(JsonSerializer.Serialize(index.Query(sln, query, 50)), "a response to '" + query + "'");
    }

    [Fact]
    public void FindingsNameFileLineAndRuleButNeverTheValue()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var findings = index.GetFindings(sln);

        Assert.NotEmpty(findings);
        Assert.All(findings, f =>
        {
            Assert.False(string.IsNullOrEmpty(f.RuleId));
            Assert.True(f.Line >= 1);
            Assert.False(string.IsNullOrEmpty(f.FilePath));
        });
        Assert.Contains(findings, f => f.FilePath.EndsWith("appsettings.json", StringComparison.OrdinalIgnoreCase));
        AssertNoSeed(JsonSerializer.Serialize(findings), "the findings list");
    }

    [Fact]
    public void SafeLiteralNextToSecretsIsStillIndexed()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        Assert.Contains(index.Query(sln, "authentication failed", 10).Hits, h => h.Kind == "literal");
        Assert.Contains(index.Query(sln, "strict", 10).Hits, h => h.Kind == "config");
    }

    [Fact]
    public void NoSeededSecretReachesAContextPackOrSymbolDetail()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        foreach (var query in new[] { "key holder", "password", "api key", "rotates", "ring authentication", "client secret", "tag pem conn opaque" })
            AssertNoSeed(JsonSerializer.Serialize(CodeContextBuilder.Build(index, sln, query, 4000)), "a context pack for '" + query + "'");

        AssertNoSeed(JsonSerializer.Serialize(CodeContextBuilder.GetSymbol(index, sln, "T:Fixture.KeyHolder")), "the symbol detail");
    }

    [Fact]
    public void ResponsesAreScannedAgainOnTheWayOut()
    {
        var scanner = new SecretScanner();
        var hit = new SymbolHit("T:N." + Seeds.EntropyToken, true, Seeds.EntropyToken, "class", "class " + Seeds.EntropyToken, null, "C:\\a\\" + Seeds.EntropyToken + ".cs", 1, 1.0);

        var cleaned = scanner.Redact(new QueryResult([hit], new Completeness(IndexLayer.L1, 1, 1, 0)));

        AssertNoSeed(JsonSerializer.Serialize(cleaned), "the egress-cleaned response");
    }
}
