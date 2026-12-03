using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AiDevHelpers.Installers.Vs2026.Core;

/// <summary>A declaration: its compiler documentation comment ID, the name as written, and the line of that name (1-based).</summary>
internal sealed class SymbolKeyEntry
{
    public SymbolKeyEntry(string key, string name, int line)
    {
        Key = key;
        Name = name;
        Line = line;
    }

    public string Key { get; }

    public string Name { get; }

    public int Line { get; }
}

/// <summary>
/// Read-only: the documentation comment IDs of the declarations in one file, from the semantic model. The code index uses them in place
/// of the keys it builds from syntax, so a key is exact (parameter types resolved, generic arity and nesting from the compiler). The
/// name and line are what the index's own syntax pass reports for the same declaration, so the two can be matched.
/// </summary>
internal static class SymbolKeyEngine
{
    public static async Task<IReadOnlyList<SymbolKeyEntry>> ListAsync(Solution solution, string file)
    {
        var found = new List<SymbolKeyEntry>();
        var documentId = solution.GetDocumentIdsWithFilePath(file).FirstOrDefault();
        var document = documentId is null ? null : solution.GetDocument(documentId);
        if (document is null)
        {
            return found;
        }

        var root = await document.GetSyntaxRootAsync().ConfigureAwait(true);
        var model = await document.GetSemanticModelAsync().ConfigureAwait(true);
        if (root is null || model is null)
        {
            return found;
        }

        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case BaseTypeDeclarationSyntax type:
                    Add(found, model, type, type.Identifier);
                    break;
                case DelegateDeclarationSyntax del:
                    Add(found, model, del, del.Identifier);
                    break;
                case EnumMemberDeclarationSyntax item:
                    Add(found, model, item, item.Identifier);
                    break;
                case MethodDeclarationSyntax method:
                    Add(found, model, method, method.Identifier);
                    break;
                case ConstructorDeclarationSyntax ctor:
                    Add(found, model, ctor, ctor.Identifier);
                    break;
                case PropertyDeclarationSyntax property:
                    Add(found, model, property, property.Identifier);
                    break;
                case EventDeclarationSyntax ev:
                    Add(found, model, ev, ev.Identifier);
                    break;
                case IndexerDeclarationSyntax indexer:
                    Add(found, model, indexer, indexer.ThisKeyword, "Item");
                    break;
                case VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax or EventFieldDeclarationSyntax } } variable:
                    Add(found, model, variable, variable.Identifier);
                    break;
            }
        }

        return found;
    }

    private static void Add(List<SymbolKeyEntry> found, SemanticModel model, SyntaxNode node, SyntaxToken token, string? name = null)
    {
        var key = model.GetDeclaredSymbol(node)?.GetDocumentationCommentId();
        if (key is null)
        {
            return;
        }

        found.Add(new SymbolKeyEntry(key, name ?? token.Text, token.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
    }
}
