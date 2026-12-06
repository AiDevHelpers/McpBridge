using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AiDevHelpers.Helpers.CodeIndexHelper;

/// <summary>
/// Layer 1: finds types and members from syntax alone, plus the first sentence of each doc comment and
/// the string literals. Text that comes from comments or literals enters the result only after
/// <see cref="SecretScanner"/> clears it; a flagged piece is dropped and reported as a finding.
/// Keys follow the documentation comment ID format; a key built from written type names rather than
/// resolved ones is marked inexact. Default parameter values and attribute arguments are not read as signature text.
/// </summary>
internal sealed partial class SyntaxSymbolExtractor
{
    private const int MinimumLiteralLength = 4;
    private const int ExcerptLength = 80;
    private const int SearchableLength = 400;
    private const int SummaryLength = 200;

    private readonly SecretScanner _scanner;
    private readonly List<ExtractedSymbol> _symbols = [];
    private readonly List<ExtractedFinding> _findings = [];

    private SyntaxSymbolExtractor(SecretScanner scanner) => _scanner = scanner;

    [GeneratedRegex("\\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex("^(.+?[.!?])(\\s|$)")]
    private static partial Regex FirstSentence();

    public static ExtractionResult Extract(string source, SecretScanner scanner)
    {
        var root = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source).GetRoot();
        var extractor = new SyntaxSymbolExtractor(scanner);
        extractor.VisitMembers(root.Members, string.Empty);
        extractor.AddLiterals(root);
        return new ExtractionResult(extractor._symbols, extractor._findings);
    }

    private void VisitMembers(SyntaxList<MemberDeclarationSyntax> members, string container)
    {
        foreach (var member in members)
        {
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax ns:
                    VisitMembers(ns.Members, Join(container, ns.Name.ToString()));
                    break;
                case BaseTypeDeclarationSyntax type:
                    VisitType(type, container);
                    break;
                case DelegateDeclarationSyntax del:
                    AddType(del, del.Identifier, del.TypeParameterList, container, "delegate", Delegate(del));
                    break;
            }
        }
    }

    private void VisitType(BaseTypeDeclarationSyntax type, string container)
    {
        var typeParameters = (type as TypeDeclarationSyntax)?.TypeParameterList;
        var qualified = Join(container, TypeName(type.Identifier.Text, typeParameters));
        AddType(type, type.Identifier, typeParameters, container, TypeKind(type), type.Identifier.Text);

        switch (type)
        {
            case EnumDeclarationSyntax en:
                foreach (var item in en.Members)
                    Add(new ExtractedSymbol($"F:{qualified}.{item.Identifier.Text}", true, item.Identifier.Text, "enum-member", $"{type.Identifier.Text}.{item.Identifier.Text}", Line(item.Identifier)), item);
                break;
            case TypeDeclarationSyntax td:
                foreach (var member in td.Members)
                    VisitTypeMember(member, qualified, type.Identifier.Text);
                break;
        }
    }

    private void VisitTypeMember(MemberDeclarationSyntax member, string qualified, string typeName)
    {
        switch (member)
        {
            case BaseTypeDeclarationSyntax nested:
                VisitType(nested, qualified);
                break;
            case DelegateDeclarationSyntax del:
                AddType(del, del.Identifier, del.TypeParameterList, qualified, "delegate", Delegate(del));
                break;
            case MethodDeclarationSyntax method:
                {
                    var arity = method.TypeParameterList?.Parameters.Count ?? 0;
                    var key = $"M:{qualified}.{method.Identifier.Text}{(arity > 0 ? "``" + arity : string.Empty)}{ParameterKey(method.ParameterList)}";
                    var exact = arity == 0 && method.ParameterList.Parameters.Count == 0;
                    Add(new ExtractedSymbol(key, exact, method.Identifier.Text, "method", $"{method.ReturnType.ToString().Trim()} {method.Identifier.Text}{ParameterSignature(method.ParameterList)}", Line(method.Identifier)), method);
                    break;
                }
            case ConstructorDeclarationSyntax ctor:
                Add(new ExtractedSymbol($"M:{qualified}.#ctor{ParameterKey(ctor.ParameterList)}", ctor.ParameterList.Parameters.Count == 0, typeName, "ctor", $"{typeName}{ParameterSignature(ctor.ParameterList)}", Line(ctor.Identifier)), ctor);
                break;
            case PropertyDeclarationSyntax property:
                Add(new ExtractedSymbol($"P:{qualified}.{property.Identifier.Text}", true, property.Identifier.Text, "property", $"{property.Type.ToString().Trim()} {property.Identifier.Text}", Line(property.Identifier)), property);
                break;
            case IndexerDeclarationSyntax indexer:
                Add(new ExtractedSymbol($"P:{qualified}.Item{ParameterKey(indexer.ParameterList)}", false, "Item", "indexer", $"{indexer.Type.ToString().Trim()} this[{string.Join(", ", indexer.ParameterList.Parameters.Select(ParameterText))}]", Line(indexer.ThisKeyword)), indexer);
                break;
            case FieldDeclarationSyntax field:
                foreach (var variable in field.Declaration.Variables)
                    Add(new ExtractedSymbol($"F:{qualified}.{variable.Identifier.Text}", true, variable.Identifier.Text, "field", $"{field.Declaration.Type.ToString().Trim()} {variable.Identifier.Text}", Line(variable.Identifier)), field);
                break;
            case EventFieldDeclarationSyntax eventField:
                foreach (var variable in eventField.Declaration.Variables)
                    Add(new ExtractedSymbol($"E:{qualified}.{variable.Identifier.Text}", true, variable.Identifier.Text, "event", $"{eventField.Declaration.Type.ToString().Trim()} {variable.Identifier.Text}", Line(variable.Identifier)), eventField);
                break;
            case EventDeclarationSyntax ev:
                Add(new ExtractedSymbol($"E:{qualified}.{ev.Identifier.Text}", true, ev.Identifier.Text, "event", $"{ev.Type.ToString().Trim()} {ev.Identifier.Text}", Line(ev.Identifier)), ev);
                break;
        }
    }

    private void AddType(SyntaxNode node, SyntaxToken identifier, TypeParameterListSyntax? typeParameters, string container, string kind, string signature) =>
        Add(new ExtractedSymbol($"T:{Join(container, TypeName(identifier.Text, typeParameters))}", true, identifier.Text, kind, signature, Line(identifier)), node);

    /// <summary>Stores the symbol with the first sentence of its doc comment, unless the scanner flags that sentence.</summary>
    private void Add(ExtractedSymbol symbol, SyntaxNode node)
    {
        var summary = SummaryOf(node);
        if (summary is not null)
        {
            var hits = _scanner.Scan(summary);
            if (hits.Count > 0)
            {
                _findings.Add(new ExtractedFinding(symbol.Line, hits[0].RuleId));
                summary = null;
            }
        }

        _symbols.Add(symbol with { Summary = summary, Text = summary is null ? null : NameTokenizer.Join(summary) });
    }

    private static string? SummaryOf(SyntaxNode node)
    {
        var comment = node.GetLeadingTrivia().Select(t => t.GetStructure()).OfType<DocumentationCommentTriviaSyntax>().LastOrDefault();
        var summary = comment?.ChildNodes().OfType<XmlElementSyntax>().FirstOrDefault(e => e.StartTag.Name.ToString() == "summary");
        if (summary is null)
            return null;

        var text = Whitespace().Replace(string.Concat(summary.Content.OfType<XmlTextSyntax>().SelectMany(t => t.TextTokens).Select(t => t.Text)), " ").Trim();
        if (text.Length == 0)
            return null;

        var sentence = FirstSentence().Match(text);
        text = sentence.Success ? sentence.Groups[1].Value : text;
        return text.Length > SummaryLength ? text[..SummaryLength] : text;
    }

    private void AddLiterals(CompilationUnitSyntax root)
    {
        var ordinal = 0;
        foreach (var token in root.DescendantTokens())
        {
            if (!token.IsKind(SyntaxKind.StringLiteralToken) && !token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken)
                && !token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken) && !token.IsKind(SyntaxKind.InterpolatedStringTextToken)
                && !token.IsKind(SyntaxKind.Utf8StringLiteralToken))
            {
                continue;
            }

            var value = token.ValueText;
            var line = Line(token);
            var hits = _scanner.Scan(value, ContextName(token));
            if (hits.Count > 0)
            {
                _findings.Add(new ExtractedFinding(line, hits[0].RuleId));
                continue;
            }

            var text = Whitespace().Replace(value, " ").Trim();
            if (text.Length < MinimumLiteralLength || !text.Any(char.IsLetter))
                continue;

            ordinal++;
            var excerpt = text.Length > ExcerptLength ? text[..ExcerptLength] : text;
            var searchable = text.Length > SearchableLength ? text[..SearchableLength] : text;
            _symbols.Add(new ExtractedSymbol($"L:{line}:{ordinal}", false, excerpt, "literal", string.Empty, line, null, NameTokenizer.Join(searchable)));
        }
    }

    /// <summary>The identifier a literal is assigned to or passed as, so "password = ..." is recognised.</summary>
    private static string? ContextName(SyntaxToken token)
    {
        for (var node = token.Parent; node is not null; node = node.Parent)
        {
            switch (node)
            {
                case VariableDeclaratorSyntax declarator:
                    return declarator.Identifier.Text;
                case PropertyDeclarationSyntax property:
                    return property.Identifier.Text;
                case AssignmentExpressionSyntax assignment:
                    return assignment.Left switch
                    {
                        MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
                        IdentifierNameSyntax identifier => identifier.Identifier.Text,
                        _ => null,
                    };
                case ArgumentSyntax { NameColon: { } nameColon }:
                    return nameColon.Name.Identifier.Text;
                case AttributeArgumentSyntax { NameEquals: { } nameEquals }:
                    return nameEquals.Name.Identifier.Text;
                case ParameterSyntax parameter:
                    return parameter.Identifier.Text;
                case MemberDeclarationSyntax:
                case StatementSyntax:
                    return null;
            }
        }

        return null;
    }

    internal static string TypeName(string name, TypeParameterListSyntax? typeParameters) =>
        typeParameters is { Parameters.Count: > 0 } ? $"{name}`{typeParameters.Parameters.Count}" : name;

    private static string TypeKind(BaseTypeDeclarationSyntax type) => type switch
    {
        EnumDeclarationSyntax => "enum",
        RecordDeclarationSyntax record => record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) ? "record-struct" : "record",
        StructDeclarationSyntax => "struct",
        InterfaceDeclarationSyntax => "interface",
        _ => "class",
    };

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

    internal static string Join(string left, string right) => left.Length == 0 ? right : $"{left}.{right}";

    private static int Line(SyntaxToken token) => token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
}
