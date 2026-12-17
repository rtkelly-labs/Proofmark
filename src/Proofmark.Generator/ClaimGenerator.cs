using Microsoft.CodeAnalysis;
using Proofmark.Generator.Binding;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;
using Proofmark.Generator.Wiring;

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
        // The claims of the project's own members and of each library forwarded by <ProofmarkDocProject>, bound
        // together against the compilation: binding reads the registrations and the library's symbols, and the
        // generated tests are compiled once against it so a claim that doesn't compile is a PM0524, never a CSxxxx.
        // Binding runs in every compilation (an edit anywhere can change what a claim binds to), and gives an
        // equatable result, so the output, which adds the tests, runs only when the tests or diagnostics change.
        var bound = DocMembers(context).Collect()
            .Combine(LibraryMembers(context).Collect())
            .Combine(Wirings(context).Collect())
            .Combine(context.CompilationProvider)
            .Select(static (input, cancellationToken) => ClaimBinder.Bind(input.Right, input.Left.Left.Left, input.Left.Left.Right, input.Left.Right, cancellationToken))
            .WithTrackingName(TrackingNames.Bind);
        // An implementation output: the IDE never runs binding on a keystroke (it measured about 300 ms on Resultful's
        // corpus), so the tests and their PM052x appear when the project builds.
        context.RegisterImplementationSourceOutput(bound, static (output, result) =>
        {
            foreach (var diagnostic in result.Diagnostics)
            {
                output.ReportDiagnostic(diagnostic.ToDiagnostic());
            }

            foreach (var test in result.Tests)
            {
                output.AddSource(test.Hint, test.Source);
            }
        });
    }

    /// <summary>
    /// The members with claims in each library source file that <c>&lt;ProofmarkDocProject&gt;</c> forwarded as an
    /// AdditionalFile; a file is read again only when its text changes.
    /// </summary>
    /// <summary>Each <c>[ProofmarkWiring]</c> class, read into an equatable model that holds no symbol.</summary>
    internal static IncrementalValuesProvider<WiringModel> Wirings(IncrementalGeneratorInitializationContext context) =>
        context.SyntaxProvider
            .ForAttributeWithMetadataName(
                WiringAnalysis.AttributeName,
                static (node, _) => node is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                static (attributed, cancellationToken) => WiringAnalysis.Analyze((INamedTypeSymbol)attributed.TargetSymbol, cancellationToken))
            .WithTrackingName(TrackingNames.Wirings);

    internal static IncrementalValuesProvider<LibraryMember> LibraryMembers(IncrementalGeneratorInitializationContext context) =>
        context.AdditionalTextsProvider
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Where(static pair => pair.Right.GetOptions(pair.Left).TryGetValue(DocSource.Metadata, out var value)
                && string.Equals(value, "true", System.StringComparison.OrdinalIgnoreCase))
            .Select(static (pair, cancellationToken) => pair.Left.GetText(cancellationToken) is { } text
                ? DocSource.Read(pair.Left.Path, text, cancellationToken)
                : EquatableArray<LibraryMember>.Empty)
            .WithTrackingName(TrackingNames.LibraryMembers)
            .SelectMany(static (members, _) => members);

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

    /// <summary>The members with claims in each forwarded library source file.</summary>
    public const string LibraryMembers = nameof(LibraryMembers);

    public const string Wirings = nameof(Wirings);

    /// <summary>
    /// The claims bound to the compilation and compile-checked: the generated tests and every claim's diagnostic. It
    /// takes the compilation, so it runs again in every compilation that has claims.
    /// </summary>
    public const string Bind = nameof(Bind);
}
