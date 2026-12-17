using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Generator.Tests.Binding;
using Proofmark.Generator.Tests.Dogfood;
using Xunit;

namespace Proofmark.Generator.Tests.Samples;

/// <summary>
/// The samples (samples/), in process: each sample library compiled from its real sources, which reach the generator
/// as <c>&lt;ProofmarkDocProject&gt;</c> forwards them, and samples/Samples.Tests/Tags.cs as the test project. eng/build.cs,
/// target Samples, runs the same claims against the packed Proofmark.Testing, as a user installs it.
/// </summary>
internal static class SampleProjects
{
    /// <summary>A claim block not run yet: its claims are kept in the doc and counted here with the code they get.</summary>
    public const string Pending = "<code lang=\"pending\">";

    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    /// <summary>The samples, by folder name.</summary>
    public static IReadOnlyList<string> Names { get; } = ["Orders", "Money", "Slugs", "Retry", "Durations", "Linq"];

    /// <summary>The samples folder.</summary>
    public static string Root { get; } = Path.Combine(OwnDocs.Root, "samples");

    /// <summary>Every sample's source files, by full path, with the sample they belong to, in sample then ordinal order.</summary>
    public static IReadOnlyList<(string Sample, string Path, string Text)> Sources() =>
    [
        .. Names.SelectMany(static name => Directory.GetFiles(Path.Combine(Root, name), "*.cs", SearchOption.AllDirectories)
            .Where(static f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(f => (name, f, File.ReadAllText(f).ReplaceLineEndings("\n")))),
    ];

    /// <summary>The sources with every pending block opened as a claims block, line for line.</summary>
    public static IReadOnlyList<(string Sample, string Path, string Text)> Opened(IReadOnlyList<(string Sample, string Path, string Text)> sources) =>
        [.. sources.Select(static s => (s.Sample, s.Path, s.Text.Replace(Pending, "<code>", StringComparison.Ordinal)))];

    /// <summary>Runs the generator over Samples.Tests, with <paramref name="sources"/> as the samples' files.</summary>
    public static Generated Generate(IReadOnlyList<(string Sample, string Path, string Text)> sources)
    {
        var token = TestContext.Current.CancellationToken;
        // The samples build with the SDK's implicit usings.
        const string Usings = "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; global using System.Threading; global using System.Threading.Tasks;";
        var libraries = sources.GroupBy(static s => s.Sample).Select(sample => (Compilation)CSharpCompilation.Create(
            sample.Key,
            [
                .. sample.Select(s => CSharpSyntaxTree.ParseText(s.Text, Parse, s.Path, System.Text.Encoding.UTF8, token)),
                CSharpSyntaxTree.ParseText(Usings, Parse, $"/{sample.Key}/Usings.cs", System.Text.Encoding.UTF8, token),
            ],
            DocProject.Platform.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))).ToList();
        var references = libraries.Select(library =>
        {
            using var image = new MemoryStream();
            var emitted = library.Emit(image, cancellationToken: token);
            Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error)));
            return MetadataReference.CreateFromImage(image.ToArray());
        }).ToList();
        var tags = File.ReadAllText(Path.Combine(Root, "Samples.Tests", "Tags.cs"));
        var compilation = CSharpCompilation.Create(
            "Samples.Tests",
            [CSharpSyntaxTree.ParseText(tags, Parse, "/samples/Samples.Tests/Tags.cs", System.Text.Encoding.UTF8, token)],
            [.. DocProject.Platform.Value, .. references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var additional = sources.Select(static s => new DocProject.Text(s.Path, s.Text)).ToArray();
        var driver = CSharpGeneratorDriver.Create([new ClaimGenerator().AsSourceGenerator()], additional, Parse, new DocProject.Options(additional));
        var ran = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, token);
        return new Generated(null, ran.GetRunResult(), output, libraries);
    }
}
