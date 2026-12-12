using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>
/// Layer 2: the links between types that syntax shows. Base lists, dependency-injection registrations
/// (<c>AddScoped&lt;IFoo, Foo&gt;()</c> and the <c>typeof</c> forms) and tests (by attribute or name, linked to the types
/// they name or construct). Targets are simple names, so a link is resolved against the index when it is read,
/// and a name that matches several types links to each of them.
/// </summary>
internal static partial class EdgeExtractor
{
    private const int MaxSubjectsPerTestClass = 20;

    private static readonly HashSet<string> TestAttributes = new(StringComparer.Ordinal)
    {
        "Fact", "Theory", "Test", "TestCase", "TestCaseSource", "TestMethod", "DataTestMethod",
    };

    private static readonly string[] TestSuffixes = ["Tests", "Test", "Specs", "Spec"];

    [GeneratedRegex("^(Try)?Add(Keyed)?(Scoped|Singleton|Transient)$|^AddHostedService$|^AddHttpClient$")]
    private static partial Regex Registration();

    public static IReadOnlyList<ExtractedEdge> Extract(string source)
    {
        var root = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source).GetRoot();
        var edges = new List<ExtractedEdge>();
        Visit(root.Members, string.Empty, edges);
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            AddRegistration(call, edges);

        return edges;
    }

    private static void Visit(SyntaxList<MemberDeclarationSyntax> members, string container, List<ExtractedEdge> edges)
    {
        foreach (var member in members)
        {
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax ns:
                    Visit(ns.Members, SyntaxSymbolExtractor.Join(container, ns.Name.ToString()), edges);
                    break;
                case TypeDeclarationSyntax type:
                    VisitType(type, container, edges);
                    break;
            }
        }
    }

    private static void VisitType(TypeDeclarationSyntax type, string container, List<ExtractedEdge> edges)
    {
        var key = "T:" + SyntaxSymbolExtractor.Join(container, SyntaxSymbolExtractor.TypeName(type.Identifier.Text, type.TypeParameterList));
        var line = type.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        foreach (var baseType in type.BaseList?.Types ?? default)
        {
            if (SimpleName(baseType.Type) is { } name)
                edges.Add(new ExtractedEdge("base", key, type.Identifier.Text, name, line));
        }

        if (IsTestClass(type))
        {
            foreach (var subject in Subjects(type).Take(MaxSubjectsPerTestClass))
                edges.Add(new ExtractedEdge("tests", key, type.Identifier.Text, subject, line));
        }

        foreach (var nested in type.Members.OfType<TypeDeclarationSyntax>())
            VisitType(nested, key[2..], edges);
    }

    private static bool IsTestClass(TypeDeclarationSyntax type) =>
        type is ClassDeclarationSyntax
        && (TestSuffixes.Any(s => type.Identifier.Text.EndsWith(s, StringComparison.Ordinal) && type.Identifier.Text.Length > s.Length)
            || type.Members.OfType<MethodDeclarationSyntax>().Any(m => m.AttributeLists.SelectMany(l => l.Attributes).Any(a => TestAttributes.Contains(AttributeName(a)))));

    private static string AttributeName(AttributeSyntax attribute)
    {
        var name = SimpleName(attribute.Name) ?? string.Empty;
        return name.EndsWith("Attribute", StringComparison.Ordinal) ? name[..^"Attribute".Length] : name;
    }

    /// <summary>The names a test class is about: its own name without the test suffix, and the types its methods construct.</summary>
    private static IEnumerable<string> Subjects(TypeDeclarationSyntax type)
    {
        var self = type.Identifier.Text;
        var found = new List<string>();
        foreach (var suffix in TestSuffixes)
        {
            if (self.EndsWith(suffix, StringComparison.Ordinal) && self.Length > suffix.Length)
            {
                found.Add(self[..^suffix.Length]);
                break;
            }
        }

        foreach (var creation in type.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
        {
            if (SimpleName(creation.Type) is { } name && name != self)
                found.Add(name);
        }

        return found.Distinct(StringComparer.Ordinal);
    }

    private static void AddRegistration(InvocationExpressionSyntax call, List<ExtractedEdge> edges)
    {
        var (method, typeArguments) = call.Expression switch
        {
            MemberAccessExpressionSyntax { Name: GenericNameSyntax g } => (g.Identifier.Text, g.TypeArgumentList.Arguments.ToList()),
            MemberAccessExpressionSyntax m => (m.Name.Identifier.Text, new List<TypeSyntax>()),
            GenericNameSyntax g => (g.Identifier.Text, g.TypeArgumentList.Arguments.ToList()),
            IdentifierNameSyntax i => (i.Identifier.Text, new List<TypeSyntax>()),
            _ => (string.Empty, new List<TypeSyntax>()),
        };
        if (!Registration().IsMatch(method))
            return;

        var line = call.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        var names = typeArguments.Select(SimpleName).Where(n => n is not null).Select(n => n!).ToList();
        if (names.Count == 0)
        {
            names = call.ArgumentList.Arguments.Select(a => a.Expression).OfType<TypeOfExpressionSyntax>().Select(t => SimpleName(t.Type)).Where(n => n is not null).Select(n => n!).ToList();
        }

        switch (names.Count)
        {
            case >= 2:
                edges.Add(new ExtractedEdge("di", null, names[0], names[1], line));
                break;
            case 1:
                var factory = call.ArgumentList.Arguments.Select(a => a.Expression).OfType<LambdaExpressionSyntax>().FirstOrDefault();
                var created = factory?.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Select(c => SimpleName(c.Type)).FirstOrDefault(n => n is not null);
                edges.Add(new ExtractedEdge("di", null, names[0], created ?? names[0], line));
                break;
        }
    }

    /// <summary>The rightmost identifier of a type as written: no namespace, no type arguments, no nullable mark.</summary>
    private static string? SimpleName(TypeSyntax? type) => type switch
    {
        IdentifierNameSyntax i => i.Identifier.Text,
        GenericNameSyntax g => g.Identifier.Text,
        QualifiedNameSyntax q => SimpleName(q.Right),
        AliasQualifiedNameSyntax a => SimpleName(a.Name),
        NullableTypeSyntax n => SimpleName(n.ElementType),
        _ => null,
    };
}
