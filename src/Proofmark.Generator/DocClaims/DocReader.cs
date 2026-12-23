using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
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
        if (node is not (BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax or BaseTypeDeclarationSyntax or BaseFieldDeclarationSyntax or EnumMemberDeclarationSyntax))
        {
            return false;
        }

        var (code, arrow, gherkin) = (false, false, false);
        SourceText? source = null;
        foreach (var trivia in node.GetLeadingTrivia())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsDocComment(trivia))
            {
                // Searched in place: the filter runs on every declaration of an edited file, so it copies nothing.
                source ??= node.SyntaxTree.GetText(cancellationToken);
                code |= Contains(source, trivia.FullSpan, "<code");
                arrow |= ContainsAny(source, trivia.FullSpan, DocText.RawArrows);
                gherkin |= Contains(source, trivia.FullSpan, DocText.GherkinTag) | Contains(source, trivia.FullSpan, DocText.GherkinTagSingleQuoted);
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
        // A field declaration declares its variables; the first one's documentation is the declaration's.
        model.GetDeclaredSymbol(node is BaseFieldDeclarationSyntax field ? field.Declaration.Variables[0] : node, cancellationToken) is { ContainingType: not { IsImplicitlyDeclared: true } } symbol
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
        var source = node.SyntaxTree.GetText(cancellationToken);
        var leading = node.GetLeadingTrivia();
        var start = leading.FullSpan.Start;
        var blocks = new List<DocBlock>();
        foreach (var (lang, lines, closed) in DocText.CodeBlocks(DocText.ContentLines(DocComments(source, leading, start))))
        {
            var docLines = lines
                .Select(line => Line(source, node.SyntaxTree.FilePath, start, line.Text, line.Offset))
                .Where(line => line.Text.Length > 0)
                .ToList();
            // A block in another language (csharp, mermaid) is code to show, even when it has an arrow such as A --> B.
            if (lang == DocText.Gherkin || ((lang is null or DocText.Claims) && docLines.Any(line => DocText.Arrows.Any(line.Text.Contains))))
            {
                blocks.Add(new DocBlock(lang, EquatableArray.From(docLines)) { Unclosed = !closed });
            }
        }

        return blocks.Count == 0
            ? null
            : new DocMember(site.DocId, site.Kind, site.Name, Spot(node.SyntaxTree.FilePath, source, node.SpanStart), EquatableArray.From(blocks));
    }

    private static bool ContainsAny(SourceText source, TextSpan span, string[] values)
    {
        foreach (var value in values)
        {
            if (Contains(source, span, value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Contains(SourceText source, TextSpan span, string value)
    {
        for (var at = span.Start; at + value.Length <= span.End; at++)
        {
            var i = 0;
            while (i < value.Length && source[at + i] == value[i])
            {
                i++;
            }

            if (i == value.Length)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The leading trivia as one text, with everything that is not a doc comment blanked to spaces (line breaks kept),
    /// so offsets in it are offsets in the source. In documentation mode None each <c>///</c> line is its own trivia,
    /// and a block spans several of them.
    /// </summary>
    private static string DocComments(SourceText source, SyntaxTriviaList leading, int start)
    {
        var text = new char[leading.FullSpan.Length];
        source.CopyTo(start, text, 0, text.Length);
        foreach (var trivia in leading)
        {
            if (IsDocComment(trivia))
            {
                continue;
            }

            for (var i = trivia.FullSpan.Start - start; i < trivia.FullSpan.End - start; i++)
            {
                text[i] = text[i] is '\n' or '\r' ? text[i] : ' ';
            }
        }

        return new string(text);
    }

    private static bool IsDocComment(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
        || (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && trivia.ToString().StartsWith("///", System.StringComparison.Ordinal));

    private static DocLine Line(SourceText source, string path, int triviaStart, string raw, int offset)
    {
        var lead = 0;
        while (lead < raw.Length && char.IsWhiteSpace(raw[lead]))
        {
            lead++;
        }

        var trimmed = raw.Trim();
        return new DocLine(DocText.Decode(trimmed), trimmed, Spot(path, source, triviaStart + offset + lead));
    }

    private static SourceSpot Spot(string path, SourceText source, int position)
    {
        var line = source.Lines.GetLinePosition(position);
        return new SourceSpot(path, line.Line + 1, line.Character + 1);
    }

    private static DocMemberKind Kind(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol => DocMemberKind.Type,
        IPropertySymbol { IsIndexer: true } => DocMemberKind.Indexer,
        IPropertySymbol => DocMemberKind.Property,
        IEventSymbol => DocMemberKind.Event,
        IFieldSymbol => DocMemberKind.Field,
        IMethodSymbol { MethodKind: MethodKind.Destructor } => DocMemberKind.Finalizer,
        IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } => DocMemberKind.Constructor,
        IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator or MethodKind.Conversion } => DocMemberKind.Operator,
        _ => DocMemberKind.Method,
    };

    private static string Name(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } => symbol.ContainingType.Name,
        IMethodSymbol { MethodKind: MethodKind.Destructor } => $"~{symbol.ContainingType.Name}",
        _ => symbol.Name,
    };
}
