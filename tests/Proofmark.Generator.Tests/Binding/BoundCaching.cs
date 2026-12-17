using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// The caching budget with binding on: a test project that references xUnit v3 and Proofmark.Testing, and a library
/// whose two files <c>&lt;ProofmarkDocProject&gt;</c> forwards. Binding reads the compilation, so it reruns on every
/// compilation; an edit that cannot change a test must give an equal result there, so the output that adds the tests
/// is <c>Cached</c>, and a forwarded file the edit did not touch is <c>Cached</c>, never read again. The binding step
/// has no tracking name (the generator's source is another slice's), so it is found as the output step's input.
/// </summary>
public sealed class BoundCaching
{
    private const string Calc = """
        namespace Lib;

        public static class Calc
        {
            /// <code>
            /// 2, 3 ── Add() ──▶ 5
            /// </code>
            public static int Add(int a, int b) => a + b;
        }
        """;

    private const string Text = """
        namespace Lib;

        public static class Text
        {
            /// <code>
            /// "ab" ── Twice() ──▶ "abab"
            /// </code>
            public static string Twice(this string s) => s + s;
        }
        """;

    private const string Tests = """
        namespace Lib.Tests;

        public static class Helper
        {
            public static int Value() => 1;
        }
        """;

    private const string CalcPath = "/lib/Calc.cs";
    private const string TextPath = "/lib/Text.cs";
    private const string Output = "ImplementationSourceOutput";

    private static readonly CSharpParseOptions Parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void A_compiler_edit_that_changes_no_claim_binds_again_to_an_equal_result_and_adds_nothing()
    {
        var (driver, compilation) = Warm(Tracked());

        var run = driver.RunGenerators(EditTests(compilation, "=> 1;", "=> 2;"), Token).GetRunResult().Results.Single();

        Assert.Null(run.Exception);
        Assert.Equal(2, run.GeneratedSources.Length);
        Assert.Equal([IncrementalStepRunReason.Unchanged], Bind(run).Outputs.Select(o => o.Reason));
        Assert.Equal([IncrementalStepRunReason.Cached], Outputs(run).SelectMany(step => step.Outputs).Select(o => o.Reason));
        Assert.Equal(
            [(CalcPath, IncrementalStepRunReason.Cached), (TextPath, IncrementalStepRunReason.Cached)],
            Forwarded(run));
    }

    [Fact]
    public void A_claim_edited_in_one_forwarded_file_reads_that_file_alone_and_rebinds()
    {
        var (driver, compilation) = Warm(Tracked());
        var old = driver.GetRunResult().Results.Single();
        var edited = Calc.Replace("2, 3 ── Add() ──▶ 5", "2, 4 ── Add() ──▶ 6", StringComparison.Ordinal);

        var run = driver.ReplaceAdditionalText(Additional(old, CalcPath), new DocProject.Text(CalcPath, edited))
            .RunGenerators(compilation, Token).GetRunResult().Results.Single();

        Assert.Null(run.Exception);
        Assert.Equal(2, run.GeneratedSources.Length);
        Assert.Equal(
            [(CalcPath, IncrementalStepRunReason.Modified), (TextPath, IncrementalStepRunReason.Cached)],
            Forwarded(run));
        Assert.Equal([IncrementalStepRunReason.Modified], Bind(run).Outputs.Select(o => o.Reason));
        Assert.Equal([IncrementalStepRunReason.Modified], Outputs(run).SelectMany(step => step.Outputs).Select(o => o.Reason));
    }

    [Fact]
    public void Fresh_options_and_texts_with_the_same_content_are_read_again_to_equal_members_and_nothing_after_reruns()
    {
        // A build hands the driver new option and text objects. A new text must be read (Roslyn can't know it is equal),
        // so the reads are Unchanged, not Cached; their members are equal, so binding and the output are reused.
        var (driver, compilation) = Warm(Tracked());
        AdditionalText[] fresh = [new DocProject.Text(CalcPath, Calc), new DocProject.Text(TextPath, Text)];

        var run = driver.ReplaceAdditionalTexts([.. fresh]).WithUpdatedAnalyzerConfigOptions(new DocProject.Options(fresh))
            .RunGenerators(compilation, Token).GetRunResult().Results.Single();

        Assert.Null(run.Exception);
        Assert.Equal(2, run.GeneratedSources.Length);
        Assert.Equal([(CalcPath, IncrementalStepRunReason.Unchanged), (TextPath, IncrementalStepRunReason.Unchanged)], Forwarded(run));
        Assert.Equal([IncrementalStepRunReason.Cached], Bind(run).Outputs.Select(o => o.Reason));
        Assert.Equal([IncrementalStepRunReason.Cached], Outputs(run).SelectMany(step => step.Outputs).Select(o => o.Reason));
    }

    [Fact]
    public void A_library_whose_member_is_gone_rebinds_to_a_different_result()
    {
        // The forwarded text is the same; only the referenced library changed, so only binding can see it.
        var (driver, compilation) = Warm(Tracked());
        var renamed = compilation.ReplaceReference(compilation.References.Last(), Library(Calc, Text.Replace("Twice", "Thrice", StringComparison.Ordinal)));

        var run = driver.RunGenerators(renamed, Token).GetRunResult().Results.Single();

        Assert.Null(run.Exception);
        Assert.Equal(["PM0523"], run.Diagnostics.Select(d => d.Id));
        Assert.Equal([(CalcPath, IncrementalStepRunReason.Cached), (TextPath, IncrementalStepRunReason.Cached)], Forwarded(run));
        Assert.Equal([IncrementalStepRunReason.Modified], Bind(run).Outputs.Select(o => o.Reason));
        Assert.Equal([IncrementalStepRunReason.Modified], Outputs(run).SelectMany(step => step.Outputs).Select(o => o.Reason));
    }

    [Fact]
    public void A_registration_no_claim_uses_binds_again_to_an_equal_result()
    {
        var (driver, compilation) = Warm(Tracked());

        var run = driver.RunGenerators(compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
            "namespace Lib.Tests;\n\npublic static class Extra\n{\n    public static int Three => 3;\n}\n\n[assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tests.Extra))]\n",
            Parse,
            "/tests/Extra.cs",
            cancellationToken: Token)), Token).GetRunResult().Results.Single();

        Assert.Null(run.Exception);
        Assert.Equal([IncrementalStepRunReason.Unchanged], Bind(run).Outputs.Select(o => o.Reason));
        Assert.Equal([IncrementalStepRunReason.Cached], Outputs(run).SelectMany(step => step.Outputs).Select(o => o.Reason));
        Assert.Equal([(CalcPath, IncrementalStepRunReason.Cached), (TextPath, IncrementalStepRunReason.Cached)], Forwarded(run));
    }

    [Fact]
    public void The_editor_runs_no_output_and_so_no_step()
    {
        var (driver, compilation) = Warm(new GeneratorDriverOptions(IncrementalGeneratorOutputKind.Implementation, trackIncrementalGeneratorSteps: true), generated: 0);

        var run = driver.RunGenerators(EditTests(compilation, "=> 1;", "=> 2;"), Token).GetRunResult().Results.Single();

        Assert.Null(run.Exception);
        Assert.Empty(run.GeneratedSources);
        Assert.Empty(run.Diagnostics);
        // With no output to feed, no step runs at all: not binding, not even reading a doc comment.
        Assert.Empty(run.TrackedOutputSteps);
        Assert.Empty(run.TrackedSteps);
    }

    private static GeneratorDriverOptions Tracked() => new(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true);

    /// <summary>The output step: the tests and diagnostics added, once per run.</summary>
    private static IncrementalGeneratorRunStep[] Outputs(GeneratorRunResult run) => [.. run.TrackedOutputSteps[Output]];

    /// <summary>The binding step, which the output step reads.</summary>
    private static IncrementalGeneratorRunStep Bind(GeneratorRunResult run) => Outputs(run).Single().Inputs.Single().Source;

    /// <summary>Each forwarded file's read, by path, with why it ran.</summary>
    private static List<(string Path, IncrementalStepRunReason Reason)> Forwarded(GeneratorRunResult run) =>
    [
        .. run.TrackedSteps[TrackingNames.LibraryMembers]
            .Select(step => (Path: ((AdditionalText)((ValueTuple<AdditionalText, Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider>)step.Inputs[0].Source.Outputs[step.Inputs[0].OutputIndex].Value).Item1).Path, step.Outputs.Single().Reason))
            .OrderBy(read => read.Path, StringComparer.Ordinal),
    ];

    private static AdditionalText Additional(GeneratorRunResult run, string path) =>
        run.TrackedSteps[TrackingNames.LibraryMembers]
            .Select(step => ((ValueTuple<AdditionalText, Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider>)step.Inputs[0].Source.Outputs[step.Inputs[0].OutputIndex].Value).Item1)
            .Single(text => text.Path == path);

    /// <summary>A driver that has run once over the test project, with the library's two files forwarded.</summary>
    private static (GeneratorDriver Driver, Compilation Compilation) Warm(GeneratorDriverOptions options, int generated = 2)
    {
        var compilation = CSharpCompilation.Create(
            "Lib.Tests",
            [CSharpSyntaxTree.ParseText(Tests, Parse, "/tests/Helper.cs", cancellationToken: Token)],
            [.. DocProject.Platform.Value, Library(Calc, Text)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        AdditionalText[] forwarded = [new DocProject.Text(CalcPath, Calc), new DocProject.Text(TextPath, Text)];
        var driver = CSharpGeneratorDriver.Create([new ClaimGenerator().AsSourceGenerator()], forwarded, Parse, new DocProject.Options(forwarded), options)
            .RunGenerators(compilation, Token);
        var first = driver.GetRunResult().Results.Single();
        Assert.Null(first.Exception);
        Assert.Empty(first.Diagnostics);
        Assert.Equal(generated, first.GeneratedSources.Length);
        return (driver, compilation);
    }

    /// <summary>The library compiled from its two files, as a reference.</summary>
    private static PortableExecutableReference Library(string calc, string text)
    {
        var library = CSharpCompilation.Create(
            "Lib",
            [CSharpSyntaxTree.ParseText(calc, Parse, CalcPath, cancellationToken: Token), CSharpSyntaxTree.ParseText(text, Parse, TextPath, cancellationToken: Token)],
            DocProject.Platform.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        Assert.True(library.Emit(image, cancellationToken: Token).Success);
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    private static Compilation EditTests(Compilation compilation, string find, string replace)
    {
        var tree = compilation.SyntaxTrees.Single();
        var text = tree.GetText(Token);
        var at = text.ToString().IndexOf(find, StringComparison.Ordinal);
        return compilation.ReplaceSyntaxTree(tree, tree.WithChangedText(text.WithChanges(new TextChange(new TextSpan(at, find.Length), replace))));
    }
}
