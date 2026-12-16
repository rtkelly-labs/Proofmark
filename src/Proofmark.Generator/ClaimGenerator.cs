using Microsoft.CodeAnalysis;
using Proofmark.Generator.DocClaims;

namespace Proofmark.Generator;

/// <summary>
/// Turns the claims in a project's XML doc comments into xUnit v3 tests. Each claim block is bound to the member its
/// doc comment belongs to, so the compiler types the claim against that member's real signature.
/// <code>
/// /// &lt;code&gt;Some(2) ── Map(x =&gt; x + 1) ──▶ Some(3)&lt;/code&gt;   ──▶ a test that calls Map and checks Some(3)
/// </code>
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ClaimGenerator : IIncrementalGenerator
{
    /// <summary>Creates the generator; the compiler calls this.</summary>
    public ClaimGenerator()
    {
    }

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Claims are translated into test cases once the claim parser (slice 2) and the value operations (slice 1)
        // land. Until then the bound members reach an output that writes nothing: Roslyn runs only the steps an
        // output needs, and the suites pin what those steps produce.
        context.RegisterSourceOutput(DocMembers(context), static (_, _) => { });
    }

    /// <summary>The documented members that carry claim blocks, one pipeline item each.</summary>
    internal static IncrementalValuesProvider<DocMember> DocMembers(IncrementalGeneratorInitializationContext context) =>
        context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, cancellationToken) => DocReader.MayHaveClaims(node, cancellationToken),
                static (syntax, cancellationToken) => DocReader.Bind(syntax.Node, syntax.SemanticModel, cancellationToken))
            .WithTrackingName(TrackingNames.DocSites)
            .Where(static site => site is not null)
            .Select(static (site, cancellationToken) => DocReader.Read(site!, cancellationToken))
            .WithTrackingName(TrackingNames.DocMembers)
            .Where(static member => member is not null)
            .Select(static (member, _) => member!)
            .WithTrackingName(TrackingNames.ClaimMembers);
}

/// <summary>The names of the generator's pipeline steps, which the incrementality suite reads.</summary>
internal static class TrackingNames
{
    /// <summary>
    /// Each declaration that passed the syntactic filter, bound to its symbol. Roslyn re-runs this step in every
    /// compilation; it holds the node, so it is the one step whose output is not a value.
    /// </summary>
    public const string DocSites = nameof(DocSites);

    /// <summary>Each bound declaration's doc comment, read; reused for every file an edit did not touch.</summary>
    public const string DocMembers = nameof(DocMembers);

    /// <summary>Each bound member with at least one claim block.</summary>
    public const string ClaimMembers = nameof(ClaimMembers);
}
