using BenchmarkDotNet.Attributes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator;

namespace Proofmark.Benchmarks;

/// <summary>
/// The claim generator as the compiler and the IDE run it, over a library shaped like Resultful (its 1169 parity claim
/// lines in the doc comments of 20 files): a cold run, then the run after each kind of keystroke, from a driver that
/// has already seen the unedited library. Each operation builds the edited compilation, as the IDE does, so binding
/// is never served from an earlier run's caches.
/// </summary>
public class GeneratorBenchmarks
{
    private const int Files = 20;

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithDocumentationMode(DocumentationMode.Parse);

    private static readonly CSharpCompilationOptions CompilationOptions = new(OutputKind.DynamicallyLinkedLibrary);

    private static readonly MetadataReference[] References = [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)];

    private SyntaxTree[] _trees = [];
    private GeneratorDriver _warm = null!;
    private CSharpCompilation _library = null!;
    private SyntaxTree _bodyEdit = null!;
    private SyntaxTree _claimEdit = null!;
    private SyntaxTree _newFile = null!;

    /// <summary>Parses the library and its edited files, and runs the generator once over the unedited library.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _trees = Trees();
        _library = Library(_trees);
        _warm = Driver().RunGenerators(_library);
        _bodyEdit = Edit(_trees[0], "var y = x * 2;", "var y = x * 3;");
        _claimEdit = Edit(_trees[0], "--&gt; ", "--&gt;  ");
        _newFile = CSharpSyntaxTree.ParseText("namespace Consumer;\n\ninternal static class Unrelated\n{\n    public const int Value = 1;\n}\n", ParseOptions, path: "/src/Unrelated.cs");
    }

    /// <summary>A first run, as in a command-line build: a new driver over a new compilation.</summary>
    [Benchmark(Baseline = true)]
    public GeneratorDriver Cold() => Driver().RunGenerators(Library(_trees));

    /// <summary>A keystroke inside a method body of a file with claims.</summary>
    [Benchmark]
    public GeneratorDriver EditBody() => _warm.RunGenerators(_library.ReplaceSyntaxTree(_trees[0], _bodyEdit));

    /// <summary>A keystroke inside a claim.</summary>
    [Benchmark]
    public GeneratorDriver EditClaim() => _warm.RunGenerators(_library.ReplaceSyntaxTree(_trees[0], _claimEdit));

    /// <summary>A file without claims added to the project.</summary>
    [Benchmark]
    public GeneratorDriver AddFile() => _warm.RunGenerators(_library.AddSyntaxTrees(_newFile));

    /// <summary>The library's files, parsed.</summary>
    internal static SyntaxTree[] Trees() =>
        [.. Corpus.ClaimSources(Files).Select((source, i) => CSharpSyntaxTree.ParseText(source, ParseOptions, path: $"/src/Part{i}.cs"))];

    internal static CSharpCompilation Library(IEnumerable<SyntaxTree> trees) =>
        CSharpCompilation.Create("Consumer", trees, References, CompilationOptions);

    internal static CSharpGeneratorDriver Driver(ISourceGenerator? generator = null) =>
        CSharpGeneratorDriver.Create([generator ?? new ClaimGenerator().AsSourceGenerator()], parseOptions: ParseOptions);

    /// <summary>The tree with the first <paramref name="find"/> replaced, reparsed incrementally as the IDE does.</summary>
    internal static SyntaxTree Edit(SyntaxTree tree, string find, string replace)
    {
        var text = tree.GetText();
        var at = text.ToString().IndexOf(find, StringComparison.Ordinal);
        return tree.WithChangedText(text.WithChanges(new TextChange(new TextSpan(at, find.Length), replace)));
    }
}
