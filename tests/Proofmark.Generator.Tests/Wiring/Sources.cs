using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.Wiring;
using Proofmark.Testing.Wiring;

namespace Proofmark.Generator.Tests.Wiring;

/// <summary>Compiles scenario sources in memory, against the platform and Proofmark.Testing.</summary>
internal static class Sources
{
    private static readonly MetadataReference[] Platform =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)),
        MetadataReference.CreateFromFile(typeof(ProofmarkWiringAttribute).Assembly.Location),
    ];

    public static CSharpCompilation Compile(IEnumerable<string> sources, params MetadataReference[] references) =>
        CSharpCompilation.Create(
            "Scenario" + Guid.NewGuid().ToString("N"),
            sources.Select((source, index) => CSharpSyntaxTree.ParseText(source, path: $"Source{index}.cs")),
            [.. Platform, .. references],
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable,
                generalDiagnosticOption: ReportDiagnostic.Error));

    public static CSharpCompilation Compile(string source) => Compile([source]);

    /// <summary>The model of the one <c>[ProofmarkWiring]</c> class in the source.</summary>
    public static WiringModel Wiring(string source) => WiringAnalysis.Analyze(WiringClass(Compile(source)), CancellationToken.None);

    public static INamedTypeSymbol WiringClass(Compilation compilation) =>
        Types(compilation.Assembly.GlobalNamespace).Single(type => type.GetAttributes()
            .Any(attribute => attribute.AttributeClass?.ToDisplayString() == WiringAnalysis.AttributeName));

    public static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol space) =>
        space.GetTypeMembers().Concat(space.GetNamespaceMembers().SelectMany(Types));
}
