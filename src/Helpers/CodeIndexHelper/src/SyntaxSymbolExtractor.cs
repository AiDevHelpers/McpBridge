using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>
/// Layer 1: finds types and members from syntax alone. It never reads string literals, doc comments,
/// attribute arguments or default values (those enter the index only through the scanner, unit 3).
/// Keys follow the documentation comment ID format; a key built from written type names rather than
/// resolved ones is marked inexact.
/// </summary>
internal static class SyntaxSymbolExtractor
{
    public static IReadOnlyList<ExtractedSymbol> Extract(string source)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var symbols = new List<ExtractedSymbol>();
        VisitMembers(((CompilationUnitSyntax)root).Members, string.Empty, symbols);
        return symbols;
    }

    private static void VisitMembers(SyntaxList<MemberDeclarationSyntax> members, string container, List<ExtractedSymbol> symbols)
    {
        foreach (var member in members)
        {
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax ns:
                    VisitMembers(ns.Members, Join(container, ns.Name.ToString()), symbols);
                    break;
                case BaseTypeDeclarationSyntax type:
                    VisitType(type, container, symbols);
                    break;
                case DelegateDeclarationSyntax del:
                    AddType(del.Identifier, del.TypeParameterList, container, TypeKind(del), Delegate(del), symbols);
                    break;
            }
        }
    }

    private static void VisitType(BaseTypeDeclarationSyntax type, string container, List<ExtractedSymbol> symbols)
    {
        var typeParameters = (type as TypeDeclarationSyntax)?.TypeParameterList;
        var qualified = Join(container, TypeName(type.Identifier.Text, typeParameters));
        AddType(type.Identifier, typeParameters, container, TypeKind(type), type.Identifier.Text, symbols);

        switch (type)
        {
            case EnumDeclarationSyntax en:
                foreach (var item in en.Members)
                    symbols.Add(new ExtractedSymbol($"F:{qualified}.{item.Identifier.Text}", true, item.Identifier.Text, "enum-member", $"{type.Identifier.Text}.{item.Identifier.Text}", Line(item.Identifier)));
                break;
            case TypeDeclarationSyntax td:
                foreach (var member in td.Members)
                    VisitTypeMember(member, qualified, type.Identifier.Text, symbols);
                break;
        }
    }

    private static void VisitTypeMember(MemberDeclarationSyntax member, string qualified, string typeName, List<ExtractedSymbol> symbols)
    {
        switch (member)
        {
            case BaseTypeDeclarationSyntax nested:
                VisitType(nested, qualified, symbols);
                break;
            case DelegateDeclarationSyntax del:
                AddType(del.Identifier, del.TypeParameterList, qualified, TypeKind(del), Delegate(del), symbols);
                break;
            case MethodDeclarationSyntax method:
                {
                    var arity = method.TypeParameterList?.Parameters.Count ?? 0;
                    var key = $"M:{qualified}.{method.Identifier.Text}{(arity > 0 ? "``" + arity : string.Empty)}{ParameterKey(method.ParameterList)}";
                    var exact = arity == 0 && method.ParameterList.Parameters.Count == 0;
                    symbols.Add(new ExtractedSymbol(key, exact, method.Identifier.Text, "method", $"{method.ReturnType.ToString().Trim()} {method.Identifier.Text}{ParameterSignature(method.ParameterList)}", Line(method.Identifier)));
                    break;
                }
            case ConstructorDeclarationSyntax ctor:
                symbols.Add(new ExtractedSymbol($"M:{qualified}.#ctor{ParameterKey(ctor.ParameterList)}", ctor.ParameterList.Parameters.Count == 0, typeName, "ctor", $"{typeName}{ParameterSignature(ctor.ParameterList)}", Line(ctor.Identifier)));
                break;
            case PropertyDeclarationSyntax property:
                symbols.Add(new ExtractedSymbol($"P:{qualified}.{property.Identifier.Text}", true, property.Identifier.Text, "property", $"{property.Type.ToString().Trim()} {property.Identifier.Text}", Line(property.Identifier)));
                break;
            case IndexerDeclarationSyntax indexer:
                symbols.Add(new ExtractedSymbol($"P:{qualified}.Item{ParameterKey(indexer.ParameterList)}", false, "Item", "indexer", $"{indexer.Type.ToString().Trim()} this[{string.Join(", ", indexer.ParameterList.Parameters.Select(ParameterText))}]", Line(indexer.ThisKeyword)));
                break;
            case FieldDeclarationSyntax field:
                foreach (var variable in field.Declaration.Variables)
                    symbols.Add(new ExtractedSymbol($"F:{qualified}.{variable.Identifier.Text}", true, variable.Identifier.Text, "field", $"{field.Declaration.Type.ToString().Trim()} {variable.Identifier.Text}", Line(variable.Identifier)));
                break;
            case EventFieldDeclarationSyntax eventField:
                foreach (var variable in eventField.Declaration.Variables)
                    symbols.Add(new ExtractedSymbol($"E:{qualified}.{variable.Identifier.Text}", true, variable.Identifier.Text, "event", $"{eventField.Declaration.Type.ToString().Trim()} {variable.Identifier.Text}", Line(variable.Identifier)));
                break;
            case EventDeclarationSyntax ev:
                symbols.Add(new ExtractedSymbol($"E:{qualified}.{ev.Identifier.Text}", true, ev.Identifier.Text, "event", $"{ev.Type.ToString().Trim()} {ev.Identifier.Text}", Line(ev.Identifier)));
                break;
        }
    }

    private static void AddType(SyntaxToken identifier, TypeParameterListSyntax? typeParameters, string container, string kind, string signature, List<ExtractedSymbol> symbols) =>
        symbols.Add(new ExtractedSymbol($"T:{Join(container, TypeName(identifier.Text, typeParameters))}", true, identifier.Text, kind, signature, Line(identifier)));

    private static string TypeName(string name, TypeParameterListSyntax? typeParameters) =>
        typeParameters is { Parameters.Count: > 0 } ? $"{name}`{typeParameters.Parameters.Count}" : name;

    private static string TypeKind(BaseTypeDeclarationSyntax type) => type switch
    {
        EnumDeclarationSyntax => "enum",
        RecordDeclarationSyntax record => record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) ? "record-struct" : "record",
        StructDeclarationSyntax => "struct",
        InterfaceDeclarationSyntax => "interface",
        _ => "class",
    };

    private static string TypeKind(DelegateDeclarationSyntax _) => "delegate";

    private static string Delegate(DelegateDeclarationSyntax del) =>
        $"{del.ReturnType.ToString().Trim()} {del.Identifier.Text}{ParameterSignature(del.ParameterList)}";

    private static string ParameterKey(BaseParameterListSyntax? list) =>
        list is null || list.Parameters.Count == 0
            ? string.Empty
            : "(" + string.Join(",", list.Parameters.Select(p => (p.Type?.ToString() ?? string.Empty).Replace(" ", string.Empty))) + ")";

    private static string ParameterSignature(BaseParameterListSyntax list) =>
        "(" + string.Join(", ", list.Parameters.Select(ParameterText)) + ")";

    /// <summary>Modifiers, type and name only: default values are dropped because they can hold literals.</summary>
    private static string ParameterText(ParameterSyntax parameter)
    {
        var modifiers = string.Concat(parameter.Modifiers.Select(m => m.Text + " "));
        return $"{modifiers}{parameter.Type?.ToString().Trim()} {parameter.Identifier.Text}".Trim();
    }

    private static string Join(string left, string right) => left.Length == 0 ? right : $"{left}.{right}";

    private static int Line(SyntaxToken token) => token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
}
