using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator.DocClaims;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// A library and its test project, in process: the library is compiled to a reference, its source reaches the test
/// project's generator as an AdditionalFile marked as <c>&lt;ProofmarkDocProject&gt;</c> marks it, and the test project
/// references xUnit v3 and Proofmark.Testing. The generated tests can be compiled and run, one method at a time.
/// </summary>
internal sealed class DocProject
{
    public const string LibPath = "/lib/Lib.cs";

    public const string ClaimsPath = "/tests/claims/lib.claims";

    private readonly List<KeyValuePair<string, string>> _globals = [];

    /// <summary>The project with a build property the generator can see, as a CompilerVisibleProperty is: build_property.Name.</summary>
    public DocProject With(string property, string value)
    {
        _globals.Add(new($"build_property.{property}", value));
        return this;
    }

    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    internal static readonly Lazy<ImmutableArray<MetadataReference>> Platform = new(() =>
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard.dll" or "mscorlib.dll"))
            .Select(path => MetadataReference.CreateFromFile(path)),
        MetadataReference.CreateFromFile(typeof(Xunit.FactAttribute).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Xunit.TheoryDataRow).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Proofmark.Testing.ClaimCheck).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Proofmark.Expressions.Parser).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Proofmark.Hosting.HostCatalog).Assembly.Location),
    ]);

    private DocProject(Compilation library, MetadataReference reference, IReadOnlyList<(string Path, string Text)> sources)
    {
        Library = library;
        LibraryReference = reference;
        Sources = sources;
    }

    public Compilation Library { get; }

    public MetadataReference LibraryReference { get; }

    /// <summary>The library's source files, each forwarded to the generator as <c>&lt;ProofmarkDocProject&gt;</c> forwards it.</summary>
    public IReadOnlyList<(string Path, string Text)> Sources { get; }

    /// <summary>A library from <paramref name="libSource"/>, which must compile.</summary>
    public static DocProject Of(string libSource) => Of([(LibPath, libSource)]);

    /// <summary>A library from several source files, by path, which must compile together.</summary>
    public static DocProject Of(IReadOnlyList<(string Path, string Text)> sources)
    {
        var library = Compile(sources);
        using var image = new MemoryStream();
        var emitted = library.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return new DocProject(library, MetadataReference.CreateFromImage(image.ToArray()), sources);
    }

    /// <summary>The library's compilation over <paramref name="sources"/>, emitted or not.</summary>
    public static CSharpCompilation Compile(IReadOnlyList<(string Path, string Text)> sources) =>
        CSharpCompilation.Create(
            "Lib",
            sources.Select(static s => CSharpSyntaxTree.ParseText(s.Text, Parse, s.Path, System.Text.Encoding.UTF8)),
            Platform.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    /// <summary>Runs the generator over a test project holding <paramref name="testSources"/>.</summary>
    public Generated Generate(params string[] testSources) => Generate(referenced: true, testSources);

    /// <summary>Runs the generator over a test project holding <paramref name="testSources"/>, which references the library only when <paramref name="referenced"/>.</summary>
    public Generated Generate(bool referenced, params string[] testSources) =>
        Generate(referenced, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary), testSources);

    /// <summary>Runs the generator over a test project with nullable reference types on, as most projects have them.</summary>
    public Generated GenerateNullable(params string[] testSources) =>
        Generate(referenced: true, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable), testSources);

    private Generated Generate(bool referenced, CSharpCompilationOptions options, string[] testSources)
    {
        var compilation = CSharpCompilation.Create(
            "Lib.Tests",
            testSources.Select((source, i) => CSharpSyntaxTree.ParseText(source, Parse, $"/tests/Test{i}.cs", System.Text.Encoding.UTF8)),
            referenced ? [.. Platform.Value, LibraryReference] : Platform.Value,
            options);
        AdditionalText[] additional = [.. Sources.Select(static s => new Text(s.Path, s.Text))];
        var driver = CSharpGeneratorDriver.Create(
            [new ClaimGenerator().AsSourceGenerator()],
            additional,
            Parse,
            new Options(additional) { Globals = [.. _globals] });
        var ran = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, TestContext.Current.CancellationToken);
        return new Generated(this, ran.GetRunResult(), output);
    }

    /// <summary>
    /// Runs the generator over a test project that references the library and forwards <paramref name="claims"/> as a
    /// <c>.claims</c> file at <paramref name="path"/>; the library's own source is not forwarded.
    /// </summary>
    public Generated GenerateClaims(string claims, string path = ClaimsPath, params string[] testSources)
    {
        var compilation = CSharpCompilation.Create(
            "Lib.Tests",
            testSources.Select((source, i) => CSharpSyntaxTree.ParseText(source, Parse, $"/tests/Test{i}.cs", System.Text.Encoding.UTF8)),
            [.. Platform.Value, LibraryReference],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var additional = new Text(path, claims);
        var driver = CSharpGeneratorDriver.Create(
            [new ClaimGenerator().AsSourceGenerator()],
            [additional],
            Parse,
            new Options(ClaimsFile.Metadata, additional) { Globals = [.. _globals] });
        var ran = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, TestContext.Current.CancellationToken);
        return new Generated(this, ran.GetRunResult(), output);
    }

    /// <summary>A forwarded file, as <c>&lt;ProofmarkDocProject&gt;</c> forwards it.</summary>
    internal sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    /// <summary>
    /// The analyzer options the <c>.targets</c> write: forwarded files, by path, carry <paramref name="metadata"/>
    /// (<c>ProofmarkDocSource=true</c> unless told otherwise).
    /// </summary>
    internal sealed class Options(string metadata, params AdditionalText[] forwarded) : AnalyzerConfigOptionsProvider
    {
        private static readonly Values None = new([]);
        private readonly Values _marked = new([new(metadata, "true")]);
        private readonly HashSet<string> _paths = new(forwarded.Select(f => f.Path), StringComparer.Ordinal);

        public Options(params AdditionalText[] forwarded)
            : this(DocSource.Metadata, forwarded)
        {
        }

        /// <summary>The build properties the project makes visible to the generator.</summary>
        public KeyValuePair<string, string>[] Globals { get; init; } = [];

        public override AnalyzerConfigOptions GlobalOptions => new Values(Globals);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => None;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _paths.Contains(textFile.Path) ? _marked : None;

        private sealed class Values(KeyValuePair<string, string>[] values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value)
            {
                var found = values.FirstOrDefault(pair => pair.Key == key);
                value = found.Value!;
                return found.Key is not null;
            }
        }
    }
}

/// <summary>One generator run over a test project: its sources, its diagnostics, and the compiled tests.</summary>
internal sealed class Generated(DocProject? project, GeneratorDriverRunResult run, Compilation output, IReadOnlyList<Compilation>? libraries = null)
{
    public GeneratorDriverRunResult Run { get; } = run;

    public Compilation Output { get; } = output;

    /// <summary>The generator's diagnostics, as <c>PM0520 (12,9): message</c>.</summary>
    public IReadOnlyList<string> Diagnostics =>
    [
        .. Run.Diagnostics.Select(d => $"{d.Id} {d.Location.GetLineSpan().Path}({d.Location.GetLineSpan().StartLinePosition.Line + 1},{d.Location.GetLineSpan().StartLinePosition.Character + 1}): {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}"),
    ];

    /// <summary>Every generated source, by hint name.</summary>
    public IReadOnlyDictionary<string, string> Sources =>
        Run.Results.Single().GeneratedSources.ToDictionary(s => s.HintName, s => s.SourceText.ToString());

    /// <summary>The compiler's errors over the test project with the generated tests in it.</summary>
    /// <summary>The compiler's warnings on the generated tests, as <c>CS1718 /lib/Lib.cs(12): message</c>.</summary>
    public IReadOnlyList<string> Warnings =>
    [
        .. Output.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true)
            .Select(d => $"{d.Id} {d.Location.GetMappedLineSpan().Path}({d.Location.GetMappedLineSpan().StartLinePosition.Line + 1}): {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}"),
    ];

    public IReadOnlyList<Diagnostic> Errors => [.. Output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error)];

    /// <summary>
    /// Runs every generated test method and returns each one's outcome: <c>null</c> when it passed, or what it threw.
    /// The library and the tests load into their own context, which is unloaded afterwards.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, Exception?>> RunTests()
    {
        Assert.Empty(Errors);
        using var tests = new MemoryStream();
        using var symbols = new MemoryStream();
        var emitted = Output.Emit(tests, symbols, options: new Microsoft.CodeAnalysis.Emit.EmitOptions(debugInformationFormat: Microsoft.CodeAnalysis.Emit.DebugInformationFormat.PortablePdb), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        var context = new AssemblyLoadContext("claims", isCollectible: true);
        try
        {
            // A library compiled here loads beside its tests; one already loaded (Proofmark.Cel) resolves from the default context.
            IEnumerable<Compilation> compiledLibraries = project is null ? libraries ?? [] : [project.Library, .. libraries ?? []];
            foreach (var compiled in compiledLibraries)
            {
                using var library = new MemoryStream();
                _ = compiled.Emit(library, cancellationToken: TestContext.Current.CancellationToken);
                _ = context.LoadFromStream(new MemoryStream(library.ToArray()));
            }

            var assembly = context.LoadFromStream(new MemoryStream(tests.ToArray()), new MemoryStream(symbols.ToArray()));
            var outcomes = new Dictionary<string, Exception?>(StringComparer.Ordinal);
            foreach (var type in assembly.GetTypes().Where(t => t.Namespace == "Proofmark.Claims" && t.IsPublic))
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    var thrown = await Record.ExceptionAsync(() => (Task)method.Invoke(Activator.CreateInstance(type), null)!);
                    outcomes[$"{type.Name}.{method.Name}"] = thrown is TargetInvocationException { InnerException: { } inner } ? inner : thrown;
                }
            }

            return outcomes;
        }
        finally
        {
            context.Unload();
        }
    }
}
