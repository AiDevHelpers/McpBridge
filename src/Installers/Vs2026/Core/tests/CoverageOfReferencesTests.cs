using Xunit;

namespace AiDevHelpers.Installers.Vs2026.Core.Tests;

public sealed class CoverageOfReferencesTests
{
    [Fact]
    public void AReferenceWithoutAMatchingCallerEditIsUncovered()
    {
        var references = new List<MethodEditEngine.Reference>
        {
            new() { File = @"C:\a.cs", Line = 3, Column = 5 },
            new() { File = @"C:\a.cs", Line = 9, Column = 1 },
        };

        var uncovered = CoverageOfReferences.Uncovered(references, [new CallerEdit(@"C:\a.cs", 9, 1, "x")]);

        Assert.Single(uncovered);
        Assert.Contains("\"line\":3", Newtonsoft.Json.JsonConvert.SerializeObject(uncovered[0]));
    }

    [Fact]
    public async Task AnInterfaceImplementationIsRelatedToItsInterfaceMember()
    {
        const string code =
            "interface IThing { int Value { get; } }\n" +
            "class Thing : IThing { public int Value { get; } }\n";
        var solution = TestSolutions.Single([(@"C:\t.cs", code)]);
        var compilation = await solution.Projects.Single().GetCompilationAsync() ?? throw new InvalidOperationException();
        var property = compilation.GetTypeByMetadataName("Thing")!.GetMembers("Value").OfType<Microsoft.CodeAnalysis.IPropertySymbol>().Single();

        var related = await CoverageOfReferences.RelatedAsync(solution, property);

        Assert.Contains(related, r => r.Contains("IThing.Value", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AMemberWithNoOverridesOrImplementationsHasNoRelatedMembers()
    {
        var solution = TestSolutions.Single([(@"C:\t.cs", "class Plain { public int Value { get; } }")]);
        var compilation = await solution.Projects.Single().GetCompilationAsync() ?? throw new InvalidOperationException();
        var property = compilation.GetTypeByMetadataName("Plain")!.GetMembers("Value").OfType<Microsoft.CodeAnalysis.IPropertySymbol>().Single();

        Assert.Empty(await CoverageOfReferences.RelatedAsync(solution, property));
    }
}
