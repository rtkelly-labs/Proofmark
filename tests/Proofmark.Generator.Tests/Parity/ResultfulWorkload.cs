using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Proofmark.Generator.Tests.Parity;

/// <summary>
/// Resultful's own doc claims as the generator meets them, binding on: Resultful's source at the parity commit
/// (Parity/Resultful), either compiled to a reference and forwarded file by file as <c>&lt;ProofmarkDocProject&gt;</c>
/// forwards it to a test project, or compiled as the project itself, so its claims are its own members'. Both carry
/// the parity registration and reference xUnit v3 and Proofmark.Testing. Shared as source: the generator suites pin
/// what one run gives (resultful.workload.txt), and the benchmarks check every run they time against that pin first,
/// so no benchmark can time a generator that binds nothing. No test framework assertion here.
/// </summary>
internal static partial class ResultfulWorkload
{
    public const string Registration = """
        [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Resultful.Option), typeof(Resultful.Result), typeof(Corpus.ResultfulTags))]

        namespace Corpus
        {
            /// <summary>The tags Resultful's claims use that Resultful has no static member for.</summary>
            public static class ResultfulTags
            {
                public static OneOf.Types.None None => default;

                public static Resultful.Unit Unit => Resultful.Unit.Value;

                /// <summary>A VoidResult compares as ("Ok", Unit) or ("Fail", its errors): its own Equals compares the errors by reference.</summary>
                [Proofmark.Testing.ProofmarkProjection]
                public static object CompareAs(Resultful.VoidResult result) => result.Match<object>(unit => ("Ok", unit), errors => ("Fail", System.Linq.Enumerable.ToList(errors)));

                /// <summary>A Result compares as ("Ok", its value) or ("Fail", its errors): its own Equals compares the errors by reference.</summary>
                [Proofmark.Testing.ProofmarkProjection]
                public static object CompareAs<T>(Resultful.Result<T> result) => result.Match<object>(value => ("Ok", value), errors => ("Fail", System.Linq.Enumerable.ToList(errors)));

                /// <summary>An Option compares as ("Some", its value) or ("None"): its own Equals compares a sequence by reference.</summary>
                [Proofmark.Testing.ProofmarkProjection]
                public static object CompareAs<T>(Resultful.Option<T> option) => option.Match<object>(value => ("Some", value), none => "None");

                /// <summary>A Result with its own error type compares as ("Ok", its value) or ("Fail", its error).</summary>
                [Proofmark.Testing.ProofmarkProjection]
                public static object CompareAs<T, TError>(Resultful.Result<T, TError> result) => result.Match<object>(value => ("Ok", value), error => ("Fail", error));

                /// <summary>A VoidResult with its own error type compares as ("Ok", Unit) or ("Fail", its error).</summary>
                [Proofmark.Testing.ProofmarkProjection]
                public static object CompareAs<TError>(Resultful.VoidResult<TError> result) => result.Match<object>(unit => ("Ok", unit), error => ("Fail", error));
            }
        }
        """;

    /// <summary>The marker the package's <c>.targets</c> put on a forwarded file.</summary>
    private const string Marker = "build_metadata.AdditionalFiles.ProofmarkDocSource";

    public static readonly CSharpParseOptions Parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    /// <summary>Resultful builds for .NET with the SDK's implicit usings.</summary>
    private static readonly CSharpParseOptions LibraryParse = Parse.WithPreprocessorSymbols("NET", "NET10_0_OR_GREATER", "NETCOREAPP");

    private const string Usings =
        "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; global using System.Threading; global using System.Threading.Tasks;";

    /// <summary>The platform, OneOf, xUnit v3 and Proofmark.Testing; <paramref name="oneOf"/> is OneOf.dll's path.</summary>
    public static ImmutableArray<MetadataReference> Platform(string oneOf) =>
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard.dll" or "mscorlib.dll"))
            .Select(path => MetadataReference.CreateFromFile(path)),
        MetadataReference.CreateFromFile(oneOf),
        MetadataReference.CreateFromFile(typeof(Xunit.FactAttribute).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Proofmark.Testing.ClaimCheck).Assembly.Location),
    ];

    /// <summary>Resultful's vendored files in <paramref name="folder"/>, each at the path it is forwarded under.</summary>
    public static ImmutableArray<(string Path, string Text)> Sources(string folder) =>
        [.. Directory.GetFiles(folder, "*.cs.txt").Order(StringComparer.Ordinal).Select(path => ("/Resultful/" + System.IO.Path.GetFileName(path)[..^4], File.ReadAllText(path)))];

    /// <summary>
    /// Resultful's files with each doc claim line replaced by its agreed rewrite, as Resultful will read once it
    /// switches: each raw line of resultful.raw.claims (<paramref name="raw"/>) is paired with the line at the same place
    /// in resultful.claims (<paramref name="rewritten"/>), and a doc comment line that reads as a raw line is given its
    /// rewrite (the first, where one raw line was rewritten two ways).
    /// </summary>
    public static ImmutableArray<(string Path, string Text)> Rewritten(ImmutableArray<(string Path, string Text)> sources, string raw, string rewritten)
    {
        static IEnumerable<string> Lines(string claims) =>
            claims.ReplaceLineEndings("\n").Split('\n').Where(line => line.StartsWith("    ", StringComparison.Ordinal)).Select(line => line[4..]);
        var rewrites = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (before, after) in Lines(raw).Zip(Lines(rewritten)))
        {
            _ = rewrites.TryAdd(before, after);
        }

        return [.. sources.Select(source => (source.Path, string.Join("\n", source.Text.ReplaceLineEndings("\n").Split('\n').Select(line =>
        {
            var at = line.IndexOf("/// ", StringComparison.Ordinal);
            return at >= 0 && line[..at].Trim().Length == 0 && rewrites.TryGetValue(Unescape(line[(at + 4)..]), out var after)
                ? line[..(at + 4)] + Escape(after)
                : line;
        }))))];

        static string Unescape(string text) => text.Replace("&lt;", "<", StringComparison.Ordinal).Replace("&gt;", ">", StringComparison.Ordinal).Replace("&amp;", "&", StringComparison.Ordinal);
        static string Escape(string text) => text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
    }

    /// <summary>Resultful's files, parsed as Resultful builds them.</summary>
    public static ImmutableArray<SyntaxTree> Trees(ImmutableArray<(string Path, string Text)> sources, CancellationToken cancellationToken) =>
    [
        .. sources.Select(source => CSharpSyntaxTree.ParseText(source.Text, LibraryParse, source.Path, Encoding.UTF8, cancellationToken)),
        CSharpSyntaxTree.ParseText(Usings, LibraryParse, "/Resultful/Usings.cs", Encoding.UTF8, cancellationToken),
    ];

    /// <summary>Resultful compiled, as a reference; it must compile.</summary>
    public static MetadataReference Library(ImmutableArray<(string Path, string Text)> sources, ImmutableArray<MetadataReference> platform, CancellationToken cancellationToken)
    {
        var library = CSharpCompilation.Create("Resultful", Trees(sources, cancellationToken), platform, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var image = new MemoryStream();
        var emitted = library.Emit(image, cancellationToken: cancellationToken);
        return emitted.Success
            ? MetadataReference.CreateFromImage(image.ToArray())
            : throw new InvalidOperationException("Resultful's vendored source does not compile: " + string.Join("; ", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(5)));
    }

    /// <summary>The registration file of a project, parsed.</summary>
    public static SyntaxTree RegistrationTree(string text = Registration) => CSharpSyntaxTree.ParseText(text, Parse, "/tests/Registration.cs", Encoding.UTF8);

    /// <summary>A test project over Resultful, as a user sets one up: the registration, Resultful referenced.</summary>
    public static CSharpCompilation TestProject(ImmutableArray<MetadataReference> platform, MetadataReference resultful, SyntaxTree registration) =>
        CSharpCompilation.Create("Resultful.Tests", [registration], [.. platform, resultful], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    /// <summary>Resultful as the project itself, its claims on its own members, with the registration.</summary>
    public static CSharpCompilation OwnProject(ImmutableArray<SyntaxTree> trees, ImmutableArray<MetadataReference> platform, SyntaxTree registration) =>
        CSharpCompilation.Create("Resultful", [.. trees, registration], platform, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    /// <summary>Resultful's files as a test project's AdditionalFiles.</summary>
    public static ImmutableArray<AdditionalText> Forwarded(ImmutableArray<(string Path, string Text)> sources) =>
        [.. sources.Select(source => (AdditionalText)new Text(source.Path, source.Text))];

    /// <summary>A driver for the claim generator, with <paramref name="forwarded"/> marked as the <c>.targets</c> mark them.</summary>
    public static GeneratorDriver Driver(ImmutableArray<AdditionalText> forwarded, GeneratorDriverOptions options = default) =>
        CSharpGeneratorDriver.Create([new ClaimGenerator().AsSourceGenerator()], forwarded, Parse, new Options(forwarded), options);

    /// <summary>
    /// What a run gave, as resultful.workload.txt pins it under <paramref name="heading"/>: the test classes and tests
    /// generated and each diagnostic code's count; a run whose generator threw says so, which never matches.
    /// </summary>
    public static string Counts(string heading, GeneratorRunResult run)
    {
        var text = new StringBuilder().Append("## ").Append(heading).Append('\n');
        if (run.Exception is { } thrown)
        {
            return text.Append("the generator threw ").Append(thrown.GetType().Name).Append(": ").Append(thrown.Message).Append('\n').ToString();
        }

        _ = text.Append(Row("test classes", run.GeneratedSources.Length))
            .Append(Row("tests", run.GeneratedSources.Sum(source => TestAttribute().Count(source.SourceText.ToString()))));
        foreach (var code in run.Diagnostics.GroupBy(d => d.Id).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            _ = text.Append(Row(code.Key, code.Count()));
        }

        return text.ToString();
    }

    /// <summary>The section of a pin file under <paramref name="heading"/>, as <see cref="Counts"/> writes it.</summary>
    public static string Section(string pin, string heading)
    {
        var start = pin.IndexOf("## " + heading + "\n", StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        var end = pin.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return (end < 0 ? pin[start..] : pin[start..end]).TrimEnd('\n') + "\n";
    }

    private static string Row(string name, int count) => $"{name,-34}{count,8}\n";

    [GeneratedRegex(@"\[global::Xunit\.(Fact|Theory)\b")]
    private static partial Regex TestAttribute();

    /// <summary>A forwarded file.</summary>
    public sealed class Text(string path, string text) : AdditionalText
    {
        private readonly SourceText _text = SourceText.From(text, Encoding.UTF8);

        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    /// <summary>The options the package's <c>.targets</c> write: forwarded files, by path, carry the marker.</summary>
    private sealed class Options(ImmutableArray<AdditionalText> forwarded) : AnalyzerConfigOptionsProvider
    {
        private static readonly Values None = new(false);
        private static readonly Values Marked = new(true);
        private readonly HashSet<string> _paths = [.. forwarded.Select(text => text.Path)];

        public override AnalyzerConfigOptions GlobalOptions => None;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => None;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _paths.Contains(textFile.Path) ? Marked : None;

        private sealed class Values(bool marked) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value)
            {
                value = "true";
                return marked && key == Marker;
            }
        }
    }
}
