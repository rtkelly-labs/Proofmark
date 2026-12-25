using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator.Model;

namespace Proofmark.Generator.DocClaims;

/// <summary>
/// Reads the doc claims of a library's source file that reached the test project as an AdditionalFile, through
/// <c>&lt;ProofmarkDocProject&gt;</c>. The file is not compiled into the test project, so there is no semantic model:
/// each documented member is keyed by what its declaration says (its type, name, kind and parameter types), and the
/// binder finds the member in the referenced library by that key. Positions are the file's own, so a diagnostic or a
/// failure points at the library's doc line.
/// <code>
/// Lib/Calc.cs: /// &lt;code&gt;2, 3 -- Add() --&gt; 5&lt;/code&gt; on Add(int a, int b) ──▶ LibraryMember(Lib.Calc · Add(int,int), …)
/// </code>
/// </summary>
internal static class DocSource
{
    /// <summary>The AdditionalFiles metadata the <c>.targets</c> sets on a forwarded library file.</summary>
    public const string Metadata = "build_metadata.AdditionalFiles.ProofmarkDocSource";

    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default
        .WithLanguageVersion(LanguageVersion.Preview)
        .WithDocumentationMode(DocumentationMode.None);

    /// <summary>The members of <paramref name="path"/> whose doc comments carry claims, in source order.</summary>
    public static EquatableArray<LibraryMember> Read(string path, SourceText text, CancellationToken cancellationToken)
    {
        var root = CSharpSyntaxTree.ParseText(text, Parse, path, cancellationToken).GetRoot(cancellationToken);
        var members = new List<LibraryMember>();
        foreach (var node in root.DescendantNodes(static node => node is not (BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax or BaseFieldDeclarationSyntax)))
        {
            if (!DocReader.MayHaveClaims(node, cancellationToken))
            {
                continue;
            }

            var key = Key(node);
            if (DocReader.Read(new DocSite(node, key.ToString(), key.Kind, key.ClaimName), cancellationToken) is { } member)
            {
                members.Add(new LibraryMember(key, member));
            }
        }

        return EquatableArray.From(members);
    }

    /// <summary>
    /// The key of a declaration the filter passed: a method, constructor, operator (by its metadata name, as a
    /// conversion is) or property, a type, or a member no claim documents (an indexer, an event, a field or enum
    /// member, a finalizer), whose claims the binder reports.
    /// </summary>
    internal static MemberKey Key(SyntaxNode node)
    {
        var type = node is BaseTypeDeclarationSyntax declared ? Container(declared) : Container(node.Parent);
        return node switch
        {
            BaseTypeDeclarationSyntax declaration => new MemberKey(type, declaration.Identifier.Text, DocMemberKind.Type, 0, EquatableArray<string>.Empty, false),
            MethodDeclarationSyntax method => new MemberKey(
                type,
                method.Identifier.Text,
                DocMemberKind.Method,
                method.TypeParameterList?.Parameters.Count ?? 0,
                Parameters(method.ParameterList),
                method.ParameterList.Parameters.FirstOrDefault()?.Modifiers.Any(SyntaxKind.ThisKeyword) == true)
            {
                Nullables = Nullables(method.ParameterList),
            },
            ConstructorDeclarationSyntax constructor => new MemberKey(type, ".ctor", DocMemberKind.Constructor, 0, Parameters(constructor.ParameterList), false)
            {
                Nullables = Nullables(constructor.ParameterList),
            },
            ConversionOperatorDeclarationSyntax conversion => new MemberKey(
                type,
                conversion.ImplicitOrExplicitKeyword.IsKind(SyntaxKind.ImplicitKeyword) ? "op_Implicit" : "op_Explicit",
                DocMemberKind.Operator,
                0,
                Parameters(conversion.ParameterList),
                false)
            {
                // Conversions from one type differ only in what they give: two explicit operators from Money name it.
                Returns = MemberKey.Normalize(conversion.Type.ToString()),
            },
            OperatorDeclarationSyntax op => new MemberKey(type, OperatorName(op), DocMemberKind.Operator, 0, Parameters(op.ParameterList), false),
            PropertyDeclarationSyntax property => new MemberKey(type, property.Identifier.Text, DocMemberKind.Property, 0, EquatableArray<string>.Empty, false),
            IndexerDeclarationSyntax => Unclaimed(type, "this[]", DocMemberKind.Indexer),
            EventDeclarationSyntax happens => Unclaimed(type, happens.Identifier.Text, DocMemberKind.Event),
            EventFieldDeclarationSyntax raised => Unclaimed(type, raised.Declaration.Variables[0].Identifier.Text, DocMemberKind.Event),
            DestructorDeclarationSyntax finalizer => Unclaimed(type, $"~{finalizer.Identifier.Text}", DocMemberKind.Finalizer),
            FieldDeclarationSyntax field => Unclaimed(type, field.Declaration.Variables[0].Identifier.Text, DocMemberKind.Field),
            _ => Unclaimed(type, ((EnumMemberDeclarationSyntax)node).Identifier.Text, DocMemberKind.Field),
        };
    }

    private static MemberKey Unclaimed(string type, string name, DocMemberKind kind) =>
        new(type, name, kind, 0, EquatableArray<string>.Empty, false);

    /// <summary>An operator's metadata name, as C# writes it in the assembly: <c>op_Addition</c>, <c>op_CheckedMultiply</c>.</summary>
    private static string OperatorName(OperatorDeclarationSyntax op)
    {
        var binary = op.ParameterList.Parameters.Count == 2;
        var name = op.OperatorToken.Kind() switch
        {
            SyntaxKind.PlusToken => binary ? "Addition" : "UnaryPlus",
            SyntaxKind.MinusToken => binary ? "Subtraction" : "UnaryNegation",
            SyntaxKind.AsteriskToken => "Multiply",
            SyntaxKind.SlashToken => "Division",
            SyntaxKind.PercentToken => "Modulus",
            SyntaxKind.AmpersandToken => "BitwiseAnd",
            SyntaxKind.BarToken => "BitwiseOr",
            SyntaxKind.CaretToken => "ExclusiveOr",
            SyntaxKind.LessThanLessThanToken => "LeftShift",
            SyntaxKind.GreaterThanGreaterThanToken => "RightShift",
            SyntaxKind.GreaterThanGreaterThanGreaterThanToken => "UnsignedRightShift",
            SyntaxKind.EqualsEqualsToken => "Equality",
            SyntaxKind.ExclamationEqualsToken => "Inequality",
            SyntaxKind.LessThanToken => "LessThan",
            SyntaxKind.GreaterThanToken => "GreaterThan",
            SyntaxKind.LessThanEqualsToken => "LessThanOrEqual",
            SyntaxKind.GreaterThanEqualsToken => "GreaterThanOrEqual",
            SyntaxKind.ExclamationToken => "LogicalNot",
            SyntaxKind.TildeToken => "OnesComplement",
            SyntaxKind.PlusPlusToken => "Increment",
            SyntaxKind.MinusMinusToken => "Decrement",
            SyntaxKind.TrueKeyword => "True",
            // false, the last token C# overloads: the parser recovers any other (operator &&) as one of these.
            _ => "False",
        };
        return op.CheckedKeyword.IsKind(SyntaxKind.CheckedKeyword) ? $"op_Checked{name}" : $"op_{name}";
    }

    /// <summary>The metadata name of the type a declaration sits in: <c>Lib.Outer+Inner`1</c>.</summary>
    private static string Container(SyntaxNode? node)
    {
        var types = new List<string>();
        var namespaces = new List<string>();
        for (var at = node; at is not null; at = at.Parent)
        {
            switch (at)
            {
                case TypeDeclarationSyntax type:
                    types.Add(type.TypeParameterList is { } list ? $"{type.Identifier.Text}`{list.Parameters.Count}" : type.Identifier.Text);
                    break;
                case BaseTypeDeclarationSyntax other:
                    types.Add(other.Identifier.Text);
                    break;
                case BaseNamespaceDeclarationSyntax space:
                    namespaces.Add(space.Name.ToString());
                    break;
            }
        }

        types.Reverse();
        namespaces.Reverse();
        var prefix = namespaces.Count == 0 ? "" : string.Join(".", namespaces) + ".";
        return prefix + string.Join("+", types);
    }

    private static EquatableArray<string> Parameters(ParameterListSyntax list) =>
        EquatableArray.From(list.Parameters.Select(parameter => MemberKey.Normalize(parameter.Type?.ToString() ?? "")).ToList());

    private static string Nullables(ParameterListSyntax list) =>
        string.Concat(list.Parameters.Select(parameter => parameter.Type is NullableTypeSyntax ? '?' : '_'));
}

/// <summary>A library member with claims, found in a forwarded source file, and the key that finds it in the library.</summary>
/// <param name="Key">What the declaration says about the member.</param>
/// <param name="Member">The member and its claim blocks; its <see cref="DocMember.DocId"/> is the key until bound.</param>
internal sealed record LibraryMember(MemberKey Key, DocMember Member);

/// <summary>
/// A member as its declaration names it, without a semantic model: enough to find it among the library's symbols.
/// Parameter types are compared as written, with namespaces, <c>global::</c>, nullable marks and spaces left out.
/// </summary>
/// <param name="Type">The containing type's metadata name, <c>Lib.Outer+Inner`1</c>.</param>
/// <param name="Name">The member's metadata name: <c>Add</c>, <c>.ctor</c>, <c>op_Implicit</c>.</param>
/// <param name="Kind">What the member is.</param>
/// <param name="Arity">How many type parameters a method declares.</param>
/// <param name="Parameters">Each parameter's type, normalised.</param>
/// <param name="IsExtension">Whether the method's first parameter is <c>this</c>.</param>
internal sealed record MemberKey(string Type, string Name, DocMemberKind Kind, int Arity, EquatableArray<string> Parameters, bool IsExtension)
{
    /// <summary>A conversion's result type, as written and reduced (<c>decimal</c>); empty for any other member.</summary>
    public string Returns { get; init; } = "";

    /// <summary>A <c>?</c> for each parameter whose type is written with one, which alone tells <c>F(int?)</c> from
    /// <c>F(int)</c>, and a <c>_</c> for any other.</summary>
    public string Nullables { get; init; } = "";

    /// <summary>The name a claim calls the member by: a constructor by its type's name.</summary>
    public string ClaimName => Kind == DocMemberKind.Constructor
        ? Type.Substring(Math.Max(Type.LastIndexOf('.'), Type.LastIndexOf('+')) + 1).Split('`')[0]
        : Name;

    /// <summary>A type as written, reduced for comparison: <c>global::System.Func&lt;T, string?&gt;</c> ──▶ <c>Func&lt;T,string&gt;</c>.</summary>
    public static string Normalize(string type)
    {
        var text = new StringBuilder(type.Length);
        var word = new StringBuilder();
        foreach (var c in type.Replace("global::", ""))
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                _ = word.Append(c);
                continue;
            }

            // A qualifier ends in a dot: drop it with the dot, keeping only the type's own name.
            if (c != '.')
            {
                _ = text.Append(word);
            }

            _ = word.Clear();
            if (c is not ('.' or '?' or ' '))
            {
                _ = text.Append(c);
            }
        }

        return text.Append(word).ToString();
    }

    /// <summary>The member as a message names it: <c>Lib.Calc.Add(int, int)</c>.</summary>
    public string Display => $"{Type}.{Name}({string.Join(", ", Parameters)}){(Returns.Length > 0 ? " to " + Returns : "")}";

    /// <inheritdoc/>
    public override string ToString() => $"{Type}.{Name}{(Arity > 0 ? "``" + Arity : "")}({string.Join(",", Parameters)}){(Returns.Length > 0 ? "~" + Returns : "")}";
}
