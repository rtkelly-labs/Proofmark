using Proofmark.Generator.Model;

namespace Proofmark.Generator.DocClaims;

/// <summary>
/// One line inside a doc comment's <c>&lt;code&gt;</c> block: its text with the XML entities decoded, and where it
/// starts in the source, so a diagnostic or a failure can point at the column the claim was written in.
/// <code>
/// "/// Some(2) -- Map(x =&gt; x + 1) --&gt; Some(3)" ──▶ DocLine("Some(2) -- Map(x => x + 1) --> Some(3)", spot of 'S')
/// </code>
/// </summary>
/// <param name="Text">The decoded line, trimmed.</param>
/// <param name="Raw">The line as written, trimmed the same way, so decoded columns can be mapped back.</param>
/// <param name="Spot">Where <paramref name="Raw"/> starts in the source.</param>
internal sealed record DocLine(string Text, string Raw, SourceSpot Spot)
{
    /// <summary>
    /// A <c>.claims</c> claim's place among its header's claims, counted before the header splits between overloads, so
    /// its key is the same whichever overload it binds; zero for a doc comment's line, numbered in its block.
    /// </summary>
    public int Ordinal { get; init; }

    /// <summary>
    /// The source column of the character at <paramref name="index"/> in <see cref="Text"/>.
    /// <code>
    /// DocLine("x => 1", "x =&amp;gt; 1", col 5) ── SourceColumn(5) ──▶ 13    ('1' sits after the 4-character entity)
    /// </code>
    /// </summary>
    public int SourceColumn(int index) => Spot.Column + DocText.RawIndex(Raw, index);
}

/// <summary>A <c>&lt;code&gt;</c> block: its non-blank lines in order, and its <c>lang</c> attribute if any.</summary>
/// <param name="Lang">The <c>lang</c> attribute (<c>gherkin</c> blocks belong to the Gherkin front end), or null.</param>
/// <param name="Lines">The non-blank lines, in order.</param>
internal sealed record DocBlock(string? Lang, EquatableArray<DocLine> Lines)
{
    /// <summary>Whether the block never closes: its lines run to the comment's end, and its claims are not run.</summary>
    public bool Unclosed { get; init; }
}

/// <summary>
/// A documented member and the claim blocks of its doc comment, bound by the semantic model. It holds no symbols or
/// syntax, so the pipeline can cache it.
/// <code>
/// /// &lt;code&gt;Some(2) -- Map(f) --&gt; Some(f(2))&lt;/code&gt;
/// public Option&lt;TOut&gt; Map&lt;TOut&gt;(Func&lt;T, TOut&gt; f)  ──▶ DocMember("M:Resultful.Option`1.Map``1(System.Func{`0,``0})", …)
/// </code>
/// </summary>
/// <param name="DocId">The member's documentation ID, as the compiler writes it in the doc XML.</param>
/// <param name="Kind">What the member is: a method, a constructor, a property, an operator or a type, or one no claim documents.</param>
/// <param name="Name">The member's name in a claim: <c>Map</c>, <c>Option</c> for a type or constructor.</param>
/// <param name="Spot">Where the member is declared.</param>
/// <param name="Blocks">Its claim blocks, in order.</param>
internal sealed record DocMember(string DocId, DocMemberKind Kind, string Name, SourceSpot Spot, EquatableArray<DocBlock> Blocks)
{
    /// <summary>The namespaces its <c>.claims</c> file imports with <c>using</c> lines; none for a doc comment.</summary>
    public EquatableArray<string> Imports { get; init; } = EquatableArray<string>.Empty;

    /// <summary>
    /// The <c>.claims</c> file, relative to its project, and its header's ordinal, which its claims' keys start with
    /// (<c>claims/lib.claims#2</c>); empty for a doc comment, whose claims' keys start with its ID.
    /// </summary>
    public string Source { get; init; } = "";
}

/// <summary>
/// A declaration that may carry claims, bound to its symbol: the pipeline's one step that holds syntax. The node
/// compares by reference, so a declaration in a file an edit did not touch is the same site, and the reading after it
/// is reused; the bound parts compare by value, so a changed ID reads the member again.
/// </summary>
/// <param name="Node">The declaration.</param>
/// <param name="DocId">The member's documentation ID.</param>
/// <param name="Kind">What the member is.</param>
/// <param name="Name">The member's name in a claim.</param>
internal sealed record DocSite(Microsoft.CodeAnalysis.SyntaxNode Node, string DocId, DocMemberKind Kind, string Name);

/// <summary>What a documented member is.</summary>
internal enum DocMemberKind
{
    /// <summary>An ordinary or extension method.</summary>
    Method,

    /// <summary>A constructor.</summary>
    Constructor,

    /// <summary>A property.</summary>
    Property,

    /// <summary>A user-defined operator or conversion.</summary>
    Operator,

    /// <summary>A type: its block is a legend, not a claim.</summary>
    Type,

    /// <summary>An indexer, which no claim form documents: its claims are reported, not run.</summary>
    Indexer,

    /// <summary>An event, which no claim form documents: its claims are reported, not run.</summary>
    Event,

    /// <summary>A field or enum member, which no claim form documents: its claims are reported, not run.</summary>
    Field,

    /// <summary>A finalizer, which no claim form documents: its claims are reported, not run.</summary>
    Finalizer,
}
