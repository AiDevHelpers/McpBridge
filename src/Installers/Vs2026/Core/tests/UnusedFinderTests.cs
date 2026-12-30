using Xunit;

namespace AiDevHelpers.Installers.Vs2026.Core.Tests;

public sealed class UnusedFinderTests
{
    private const string Code =
        "class C\n" +
        "{\n" +
        "    private int Unused() { return 1; }\n" +
        "    private int Used() { return 2; }\n" +
        "    private int Caller() { return Used(); }\n" +
        "    public int Api() { return 3; }\n" +
        "}\n";

    [Fact]
    public async Task APrivateMemberWithNoReferenceIsListed()
    {
        var found = (await UnusedFinder.FindAsync(TestSolutions.Single([(@"C:\u.cs", Code)]), null, includePublic: false)).Unused;

        var names = found.Select(f => Newtonsoft.Json.JsonConvert.SerializeObject(f)).ToList();
        Assert.Contains(names, n => n.Contains("C.Unused()", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AUsedPrivateMemberIsNotListed()
    {
        var found = (await UnusedFinder.FindAsync(TestSolutions.Single([(@"C:\u.cs", Code)]), null, includePublic: false)).Unused;

        var names = found.Select(f => Newtonsoft.Json.JsonConvert.SerializeObject(f)).ToList();
        Assert.DoesNotContain(names, n => n.Contains("C.Used()", StringComparison.Ordinal));
    }

    [Fact]
    public async Task APublicMemberIsListedOnlyWhenAsked()
    {
        var solution = TestSolutions.Single([(@"C:\u.cs", Code)]);

        var without = (await UnusedFinder.FindAsync(solution, null, includePublic: false)).Unused;
        var with = (await UnusedFinder.FindAsync(solution, null, includePublic: true)).Unused;

        var withNames = with.Select(f => Newtonsoft.Json.JsonConvert.SerializeObject(f)).ToList();
        Assert.DoesNotContain(without.Select(f => Newtonsoft.Json.JsonConvert.SerializeObject(f)), n => n.Contains("C.Api()", StringComparison.Ordinal));
        Assert.Contains(withNames, n => n.Contains("C.Api()", StringComparison.Ordinal));
    }
}
