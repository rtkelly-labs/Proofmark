using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.DocClaims;

/// <summary>
/// Reads the claim blocks of a declaration's doc comment and binds them to the declared symbol through the semantic
/// model. It reads the comment's trivia as text, so it works whatever the documentation mode, and it keeps the source
/// position of every line.
/// </summary>
internal static class DocReader
{
    /// <summary>
    /// Whether <paramref name="node"/> may carry claims: a declaration whose leading trivia holds a <c>&lt;code&gt;</c>
    /// tag and either the claim arrow or a Gherkin block (whose steps may have no arrow). This is the generator's cheap
    /// syntactic filter; it allocates only for comments.
    /// </summary>
    public static bool MayHaveClaims(SyntaxNode node, CancellationToken cancellationToken)
    {
        if (node is not (BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax or BaseTypeDeclarationSyntax))
        {
            return false;
        }

        var (code, arrow, gherkin) = (false, false, false);
        foreach (var trivia in node.GetLeadingTrivia())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsDocComment(trivia))
            {
                var text = trivia.ToFullString();
                code |= text.Contains("<code");
                arrow |= text.Contains(DocText.Arrow);
                gherkin |= text.Contains(DocText.GherkinTag) || text.Contains(DocText.GherkinTagSingleQuoted);
            }
        }

        return code && (arrow || gherkin);
    }

    /// <summary>
    /// The declaration bound to its symbol, or null when the declaration is in broken code: its symbol inside a type
    /// the compiler declared implicitly (or missing). Binding is redone in every compilation, since an edit elsewhere
    /// can change a member's ID; reading the comment is not.
    /// </summary>
    public static DocSite? Bind(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken) =>
        // A member of broken code sits in a type the compiler made up to recover (<invalid-global-code>), which generated
        // code can't name. The null check is defensive: no declaration this filter passes is known to lack a symbol.
        model.GetDeclaredSymbol(node, cancellationToken) is { ContainingType: not { IsImplicitlyDeclared: true } } symbol
            // A declared method, property or type always has an ID; only symbols such as locals and labels lack one.
            ? new DocSite(node, symbol.GetDocumentationCommentId()!, Kind(symbol), Name(symbol))
            : null;

    /// <summary>
    /// The documented member and its claim blocks, or null when no block holds a claim arrow or is Gherkin. It reads
    /// syntax alone, so Roslyn reuses it for every declaration in a file an edit did not touch.
    /// </summary>
    public static DocMember? Read(DocSite site, CancellationToken cancellationToken)
    {
        var node = site.Node;
        var leading = node.GetLeadingTrivia();
        var start = leading.FullSpan.Start;
        var blocks = new List<DocBlock>();
        foreach (var (lang, lines) in DocText.CodeBlocks(DocText.ContentLines(DocComments(leading, start))))
        {
            var docLines = lines
                .Select(line => Line(node.SyntaxTree, start, line.Text, line.Offset, cancellationToken))
                .Where(line => line.Text.Length > 0)
                .ToList();
            if (lang == DocText.Gherkin || docLines.Any(line => line.Text.Contains(DocText.Arrow)))
            {
                blocks.Add(new DocBlock(lang, EquatableArray.From(docLines)));
            }
        }

        return blocks.Count == 0
            ? null
            : new DocMember(site.DocId, site.Kind, site.Name, Spot(node.SyntaxTree, node.SpanStart, cancellationToken), EquatableArray.From(blocks));
    }

    /// <summary>
    /// The leading trivia as one text, with everything that is not a doc comment blanked to spaces (line breaks kept),
    /// so offsets in it are offsets in the source. In documentation mode None each <c>///</c> line is its own trivia,
    /// and a block spans several of them.
    /// </summary>
    private static string DocComments(SyntaxTriviaList leading, int start)
    {
        var text = new System.Text.StringBuilder(leading.ToFullString());
        foreach (var trivia in leading.Where(t => !IsDocComment(t)))
        {
            for (var i = trivia.FullSpan.Start - start; i < trivia.FullSpan.End - start; i++)
            {
                text[i] = text[i] is '\n' or '\r' ? text[i] : ' ';
            }
        }

        return text.ToString();
    }

    private static bool IsDocComment(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
        || (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && trivia.ToString().StartsWith("///", System.StringComparison.Ordinal));

    private static DocLine Line(SyntaxTree tree, int triviaStart, string raw, int offset, CancellationToken cancellationToken)
    {
        var lead = raw.Length - raw.TrimStart().Length;
        var trimmed = raw.Trim();
        return new DocLine(DocText.Decode(trimmed), trimmed, Spot(tree, triviaStart + offset + lead, cancellationToken));
    }

    private static SourceSpot Spot(SyntaxTree tree, int position, CancellationToken cancellationToken)
    {
        var line = tree.GetText(cancellationToken).Lines.GetLinePosition(position);
        return new SourceSpot(tree.FilePath, line.Line + 1, line.Character + 1);
    }

    private static DocMemberKind Kind(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol => DocMemberKind.Type,
        IPropertySymbol => DocMemberKind.Property,
        IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } => DocMemberKind.Constructor,
        IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } => DocMemberKind.Operator,
        _ => DocMemberKind.Method,
    };

    private static string Name(ISymbol symbol) =>
        symbol is IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } ? symbol.ContainingType.Name : symbol.Name;
}
