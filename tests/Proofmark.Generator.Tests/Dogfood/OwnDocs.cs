using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.Tests.Binding;
using Xunit;

namespace Proofmark.Generator.Tests.Dogfood;

/// <summary>
/// Proofmark.Cel's own doc claims, in process: its real source files reach the generator as a
/// <c>&lt;ProofmarkDocProject&gt;</c> forwards them, and the test project is tests/Proofmark.DocTests (its
/// <c>Terms.cs</c>) compiled against the Proofmark.Cel this suite loads. eng/build.cs, target DocTests, runs the same
/// claims against the packed packages, as a user installs them.
/// </summary>
internal static class OwnDocs
{
    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    /// <summary>The repository root: the folder holding global.json.</summary>
    public static string Root { get; } = FindRoot();

    /// <summary>Proofmark.Cel's source files, by full path, in ordinal order.</summary>
    public static IReadOnlyList<(string Path, string Text)> CelSources() =>
    [
        .. Directory.GetFiles(Path.Combine(Root, "src", "Proofmark.Cel"), "*.cs", SearchOption.AllDirectories)
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(static f => (f, File.ReadAllText(f).ReplaceLineEndings("\n"))),
    ];

    /// <summary>Runs the generator over the doc-test project, with <paramref name="sources"/> as Proofmark.Cel's files.</summary>
    public static Generated Generate(IReadOnlyList<(string Path, string Text)> sources)
    {
        var terms = File.ReadAllText(Path.Combine(Root, "tests", "Proofmark.DocTests", "Terms.cs"));
        var compilation = CSharpCompilation.Create(
            "Proofmark.DocTests",
            [CSharpSyntaxTree.ParseText(terms, Parse, "/tests/Terms.cs", System.Text.Encoding.UTF8)],
            [.. DocProject.Platform.Value, MetadataReference.CreateFromFile(typeof(Values.Value).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var additional = sources.Select(static s => new DocProject.Text(s.Path, s.Text)).ToArray();
        var driver = CSharpGeneratorDriver.Create(
            [new ClaimGenerator().AsSourceGenerator()],
            additional,
            Parse,
            new DocProject.Options(additional));
        var ran = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, TestContext.Current.CancellationToken);
        return new Generated(null, ran.GetRunResult(), output);
    }

    private static string FindRoot()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "global.json")))
        {
            directory = Path.GetDirectoryName(directory)!;
        }

        return directory;
    }
}
