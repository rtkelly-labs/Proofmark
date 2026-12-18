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
        // A .claims file's members bind with the project's own, by doc ID, which resolves in referenced assemblies too.
        var bound = DocMembers(context).Collect()
            .Combine(ClaimsFiles(context).Collect())
            .Combine(LibraryMembers(context).Collect())
            .Combine(Wirings(context).Collect())
            .Combine(context.CompilationProvider)
            .Combine(context.AnalyzerConfigOptionsProvider.Select(static (options, _) => Timed(options.GlobalOptions)))
            .Select(static (input, cancellationToken) => Bind(input.Left.Right, input.Left.Left.Left.Left.Left, input.Left.Left.Left.Left.Right, input.Left.Left.Left.Right, input.Left.Left.Right, input.Right, cancellationToken))
            .WithTrackingName(TrackingNames.Bind);
        // An implementation output: the IDE never runs binding on a keystroke (it measured about 300 ms on Resultful's
        // corpus), so the tests and their PM052x and PM053x appear when the project builds.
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
    /// Binds the own members and each <c>.claims</c> file's together, in one call, so the tests are compiled and named
    /// once; a file's PM0529, PM0530 and PM0520 for an import that names no namespace come first, at its lines.
    /// </summary>
    private static BindResult Bind(
        Compilation compilation,
        System.Collections.Immutable.ImmutableArray<DocMember> own,
        System.Collections.Immutable.ImmutableArray<ClaimsFileRead> files,
        System.Collections.Immutable.ImmutableArray<LibraryMember> library,
        System.Collections.Immutable.ImmutableArray<WiringModel> wirings,
        bool timed,
        CancellationToken cancellationToken)
    {
        var result = ClaimBinder.Bind(compilation, [.. own, .. files.SelectMany(static file => file.Members)], library, wirings, timed, cancellationToken);
        var problems = files.SelectMany(static file => file.Problems)
            .Select(static problem => new ClaimDiagnostic(
                problem.Kind == ClaimsFileProblemKind.NotAClaim ? ClaimDiagnostics.NotAClaim : ClaimDiagnostics.NoHeader,
                problem.Message,
                problem.Spot))
            .Concat(files.SelectMany(static file => file.Imports)
                .Where(import => !ClaimScope.IsNamespace(compilation, import.Namespace))
                .Select(static import => new ClaimDiagnostic(
                    ClaimDiagnostics.UnknownName,
                    $"'using {import.Namespace}' names no namespace of the project or the assemblies it references",
                    import.Spot)))
            .ToList();
        return problems.Count == 0 ? result : result with { Diagnostics = EquatableArray.From([.. problems, .. result.Diagnostics]) };
    }

    /// <summary>
    /// Each <c>.claims</c> file that <c>&lt;ProofmarkClaimsFile&gt;</c> forwarded as an AdditionalFile, read into its
    /// members; a file is read again only when its text changes, and an edit to one file reads no other.
    /// </summary>
    internal static IncrementalValuesProvider<ClaimsFileRead> ClaimsFiles(IncrementalGeneratorInitializationContext context) =>
        context.AdditionalTextsProvider
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Where(static pair => pair.Right.GetOptions(pair.Left).TryGetValue(ClaimsFile.Metadata, out var value)
                && string.Equals(value, "true", System.StringComparison.OrdinalIgnoreCase))
            .Select(static (pair, cancellationToken) => pair.Left.GetText(cancellationToken) is { } text
                ? ClaimsFile.Read(pair.Left.Path, text, cancellationToken, Relative(pair.Left.Path, pair.Right.GlobalOptions))
                : ClaimsFileRead.Empty)
            .WithTrackingName(TrackingNames.ClaimsFiles);

    /// <summary>Whether the build asked each claim to report how long it took to bind (PM0539): ProofmarkTimings=true.</summary>
    internal static bool Timed(Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions options) =>
        options.TryGetValue("build_property.ProofmarkTimings", out var value) && string.Equals(value, "true", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The file relative to the project, which a claim's key names so it is the same wherever the project is built;
    /// null when the build names no project directory or the file is outside it.
    /// </summary>
    internal static string? Relative(string path, Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions options)
    {
        var root = options.TryGetValue("build_property.MSBuildProjectDirectory", out var project) ? project.TrimEnd('/', '\\') : "";
        return root.Length > 0 && path.Length > root.Length + 1 && path.StartsWith(root, System.StringComparison.Ordinal) && path[root.Length] is '/' or '\\'
            ? path.Substring(root.Length + 1)
            : null;
    }

    /// <summary>Each <c>[ProofmarkWiring]</c> class, read into an equatable model that holds no symbol.</summary>
    internal static IncrementalValuesProvider<WiringModel> Wirings(IncrementalGeneratorInitializationContext context) =>
        context.SyntaxProvider
            .ForAttributeWithMetadataName(
                WiringAnalysis.AttributeName,
                static (node, _) => node is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                static (attributed, cancellationToken) => WiringAnalysis.Analyze((INamedTypeSymbol)attributed.TargetSymbol, cancellationToken))
            .WithTrackingName(TrackingNames.Wirings);

    /// <summary>
    /// The members with claims in each library source file that <c>&lt;ProofmarkDocProject&gt;</c> forwarded as an
    /// AdditionalFile; a file is read again only when its text changes.
    /// </summary>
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

    /// <summary>Each forwarded <c>.claims</c> file, read into its members and its PM0529.</summary>
    public const string ClaimsFiles = nameof(ClaimsFiles);

    public const string Wirings = nameof(Wirings);

    /// <summary>
    /// The claims bound to the compilation and compile-checked: the generated tests and every claim's diagnostic. It
    /// takes the compilation, so it runs again in every compilation that has claims.
    /// </summary>
    public const string Bind = nameof(Bind);
}
