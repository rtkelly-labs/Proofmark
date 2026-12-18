using System.Collections.Immutable;
using BenchmarkDotNet.Attributes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator;

namespace Proofmark.Benchmarks;

/// <summary>
/// A test project over Resultful, as a user sets one up: Resultful's source at the parity commit, forwarded by
/// <c>&lt;ProofmarkDocProject&gt;</c>, with its tags registered. The build is measured with the generator off and on, in
/// the same job, so the two compare; a keystroke in the test project is measured with binding on, as the compiler
/// server and the IDE both run it today.
/// </summary>
public class CorpusBuildBenchmarks
{
    private const string Registration = """
        [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Resultful.Option), typeof(Resultful.Result), typeof(Corpus.ResultfulTags))]

        namespace Corpus
        {
            public static class ResultfulTags
            {
                public static OneOf.Types.None None => default;

                public static Resultful.Unit Unit => Resultful.Unit.Value;

                [Proofmark.Testing.ProofmarkProjection]
                public static object CompareAs(Resultful.VoidResult result) => result.Match<object>(unit => unit, errors => System.Linq.Enumerable.ToList(errors));
            }
        }
        """;

    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private ImmutableArray<AdditionalText> _sources;
    private ImmutableArray<MetadataReference> _references;
    private GeneratorDriver _warm = null!;
    private CSharpCompilation _project = null!;
    private CSharpCompilation _edited = null!;

    /// <summary>Compiles Resultful, and runs the generator once over the unedited test project.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Corpus", "resultful");
        var files = Directory.GetFiles(folder, "*.cs.txt").Order(StringComparer.Ordinal).ToList();
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard.dll" or "mscorlib.dll"))
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(OneOf.OneOf<,>).Assembly.Location))
            .ToList();
        var usings = CSharpSyntaxTree.ParseText("global using System; global using System.Collections.Generic; global using System.Linq; global using System.Threading.Tasks;", Parse);
        var resultful = CSharpCompilation.Create(
            "Resultful",
            files.Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), Parse, path)).Append(usings),
            platform,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var image = new MemoryStream();
        if (!resultful.Emit(image).Success)
        {
            throw new InvalidOperationException("Resultful's vendored source does not compile");
        }

        _references =
        [
            .. platform,
            MetadataReference.CreateFromImage(image.ToArray()),
            MetadataReference.CreateFromFile(typeof(Xunit.FactAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Proofmark.Testing.ClaimCheck).Assembly.Location),
        ];
        _sources = [.. files.Select(path => (AdditionalText)new Forwarded("/Resultful/" + Path.GetFileName(path)[..^4], File.ReadAllText(path)))];
        _project = Project();
        var tree = _project.SyntaxTrees.Single();
        var text = tree.GetText();
        var at = text.ToString().IndexOf("=> default;", StringComparison.Ordinal);
        _edited = _project.ReplaceSyntaxTree(tree, tree.WithChangedText(text.WithChanges(new TextChange(new TextSpan(at, 11), "=> default ;"))));
        _warm = Driver().RunGenerators(_project);
    }

    /// <summary>The test project built without the generator.</summary>
    [Benchmark(Baseline = true)]
    public bool BuildOff() => Emit(Project());

    /// <summary>The test project built with the generator: Resultful's doc claims bound, compiled and emitted as tests.</summary>
    [Benchmark]
    public bool BuildOn()
    {
        _ = Driver().RunGeneratorsAndUpdateCompilation(Project(), out var output, out _);
        return Emit(output);
    }

    /// <summary>A keystroke in the test project, from a driver that has seen it: binding reruns.</summary>
    [Benchmark]
    public GeneratorDriver Keystroke() => _warm.RunGenerators(_edited);

    private CSharpCompilation Project() => CSharpCompilation.Create(
        "Resultful.Tests",
        [CSharpSyntaxTree.ParseText(Registration, Parse, "/tests/Registration.cs")],
        _references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private CSharpGeneratorDriver Driver() =>
        CSharpGeneratorDriver.Create([new ClaimGenerator().AsSourceGenerator()], _sources, Parse, new ForwardedOptions(_sources));

    private static bool Emit(Compilation compilation)
    {
        using var image = new MemoryStream();
        return compilation.Emit(image).Success;
    }

    /// <summary>A library file, as <c>&lt;ProofmarkDocProject&gt;</c> forwards it.</summary>
    private sealed class Forwarded(string path, string text) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(text);

        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    /// <summary>The options the package's <c>.targets</c> write: forwarded files carry <c>ProofmarkDocSource=true</c>.</summary>
    private sealed class ForwardedOptions(ImmutableArray<AdditionalText> forwarded) : AnalyzerConfigOptionsProvider
    {
        private static readonly Options None = new(false);
        private static readonly Options Marked = new(true);

        public override AnalyzerConfigOptions GlobalOptions => None;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => None;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => forwarded.Contains(textFile) ? Marked : None;

        private sealed class Options(bool marked) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value)
            {
                value = "true";
                return marked && key == "build_metadata.AdditionalFiles.ProofmarkDocSource";
            }
        }
    }
}
