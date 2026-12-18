using CsCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Proofmark.Generator.Binding;
using Proofmark.Generator.DocClaims;
using Proofmark.Generator.Model;
using Proofmark.Testing;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// Claims about a library the test project does not own, in a standalone <c>.claims</c> file: each block names its
/// member by documentation ID, is resolved against the referenced assemblies, and is bound, lowered and emitted as a
/// doc claim is, with every diagnostic and failure at the <c>.claims</c> file's own line. The library's source is never
/// forwarded: it is a compiled reference, as a NuGet package is.
/// </summary>
public sealed class ClaimsFiles
{
    private const string Path = DocProject.ClaimsPath;

    private const string Lib = """
        namespace Lib;

        public static class Calc
        {
            public static int Add(int a, int b) => a + b;
        }

        public readonly record struct Box(int Value)
        {
            public static implicit operator Box(int value) => new(value);
        }
        """;

    private static readonly Lazy<DocProject> Library = new(() => DocProject.Of(Lib));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Claims(string claim) => $"""
        # Lib's arithmetic, claimed from outside.
        M:Lib.Calc.Add(System.Int32,System.Int32)
            {claim}
        """;

    [Fact]
    public async Task A_valid_claim_is_bound_emitted_compiled_and_passes()
    {
        var generated = Library.Value.GenerateClaims(Claims("2, 3 -- Add() --> 5"));

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(["Calc_Add_Claims.Line_3"], outcomes.Keys);
        Assert.Null(outcomes["Calc_Add_Claims.Line_3"]);
    }

    /// <summary>A property, a constructor and a conversion are named by their IDs and claimed as their doc comments would claim them; a helper the test project registers gives the property its receiver.</summary>
    [Fact]
    public async Task A_property_a_constructor_and_a_conversion_are_claimed_by_their_IDs()
    {
        var generated = Library.Value.GenerateClaims("""
            P:Lib.Box.Value
                B(3) -- Value --> 3
            M:Lib.Box.#ctor(System.Int32)
                Box(3) -- ToString() --> "Box { Value = 3 }"
            M:Lib.Box.op_Implicit(System.Int32)~Lib.Box
                3 --> 3
            """,
            DocProject.ClaimsPath,
            """
            [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tests.Boxes))]

            namespace Lib.Tests;

            public static class Boxes
            {
                public static Lib.Box B(int value) => new(value);
            }
            """);

        Assert.Empty(generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(3, outcomes.Count);
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Fact]
    public async Task An_altered_claim_fails_with_PM0501_at_its_claims_line()
    {
        var generated = Library.Value.GenerateClaims(Claims("2, 3 -- Add() --> 6"));

        var failure = Assert.IsType<ClaimFailedException>((await generated.RunTests())["Calc_Add_Claims.Line_3"]);
        Assert.Equal("PM0501", failure.Code);
        Assert.Equal("PM0501 2, 3 -- Add() --> 6 does not hold: it gave 5", failure.Message);
        Assert.Contains($"{Path}:line 3", failure.StackTrace, StringComparison.Ordinal);
    }

    [Fact]
    public void A_claim_that_cant_bind_is_PM0520_at_its_claims_line_and_no_generated_code_fails()
    {
        var generated = Library.Value.GenerateClaims(Claims("2, 3 -- Add() --> Sum(5)"));

        Assert.Equal(
            [$"PM0520 {Path}(3,23): 'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]"],
            generated.Diagnostics);
        Assert.Empty(generated.Errors);
    }

    [Fact]
    public void A_header_no_referenced_assembly_has_is_PM0523_at_its_line()
    {
        var generated = Library.Value.GenerateClaims("M:Lib.Calc.Ad(System.Int32,System.Int32)\n    2, 3 -- Ad() --> 5\n");

        Assert.Equal(
            [$"PM0523 {Path}(1,1): M:Lib.Calc.Ad(System.Int32,System.Int32) is not in the assemblies this project references; check the package reference and the documentation ID"],
            generated.Diagnostics);
        Assert.Empty(generated.Sources);
    }

    /// <summary>A header that is a method or property ID only in its prefix resolves to nothing, and never throws.</summary>
    [Theory]
    [InlineData("M:(")]
    [InlineData("M:Lib.Calc.Add(System.Int32,")]
    [InlineData("M:Lib.Calc.Add(System.Collections.Generic.List{System.Int32)")]
    [InlineData("M:#ctor")]
    [InlineData("P:.")]
    public void A_garbled_member_ID_is_PM0523_at_its_line(string header)
    {
        var generated = Library.Value.GenerateClaims($"{header}\n    2, 3 -- Add() --> 5\n");

        Assert.Equal(
            [$"PM0523 {Path}(1,1): {header} is not in the assemblies this project references; check the package reference and the documentation ID"],
            generated.Diagnostics);
    }

    [Theory]
    [InlineData("T:Lib.Calc", "'T:Lib.Calc' names a type; a claims file names a member, the type then its name, such as Calc.Add")]
    [InlineData("F:Lib.Calc.Zero", "'F:Lib.Calc.Zero' names a field or an event, which a claim can't call; name a method or a property, such as Calc.Add")]
    [InlineData("E:Lib.Calc.Changed", "'E:Lib.Calc.Changed' names a field or an event, which a claim can't call; name a method or a property, such as Calc.Add")]
    [InlineData("M:", "'M:' is not a member's documentation ID; write the member's name at the margin, such as Calc.Add")]
    public async Task A_header_that_names_no_member_is_PM0529_and_its_claims_are_not_read_as_anothers(string header, string message)
    {
        var generated = Library.Value.GenerateClaims($"{header}\n    2, 3 -- Add() --> 6\nM:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> 5\n");

        Assert.Equal([$"PM0529 {Path}(1,1): {message}"], generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(["Calc_Add_Claims.Line_4"], outcomes.Keys);
        Assert.Null(outcomes["Calc_Add_Claims.Line_4"]);
    }

    /// <summary>Each 12-errors.md row about a <c>.claims</c> file gives the whole message its example reports; claims-files.md's are its own blocks (Docs/DocExamples).</summary>
    [Theory]
    [InlineData("12-errors.md", "PM0529", "T:Lib.Calc", "1,1")]
    [InlineData("12-errors.md", "PM0530", "M:Lib.Calc.Add(System.Int32,System.Int32)\n    adds two numbers", "2,5")]
    public void A_documented_message_is_the_one_its_example_reports(string doc, string code, string head, string at)
    {
        var row = File.ReadAllLines(System.IO.Path.Combine(Dogfood.OwnDocs.Root, "docs", doc)).Single(line => line.StartsWith($"| {code} |", StringComparison.Ordinal));
        var message = row.Split(" | ")[^1].TrimEnd('|', ' ').Trim('`');

        var generated = Library.Value.GenerateClaims($"{head}\n    2, 3 -- Add() --> 5\n");

        Assert.Equal([$"{code} {Path}({at}): {message}"], generated.Diagnostics);
    }

    [Fact]
    public void A_definition_in_a_claims_tail_is_a_note_that_says_where_it_belongs()
    {
        var generated = Library.Value.GenerateClaims("Lib.Calc.Add\n    1, two -- Add() --> 3    (two = 2)\n    1, twox -- Add() --> 3    (two = 2)\n");

        Assert.Equal(
            [
                $"PM0525 {Path}(2,8): 'two' is defined in a note, and a definition in a note isn't read: put (two = 2) on its own line above the claim",
                $"PM0525 {Path}(3,8): 'twox' is a stand-in, which is not run as a test yet; define it in the block, such as (twox = x => x + 1)",
            ],
            generated.Diagnostics);
    }

    [Fact]
    public void A_second_definition_of_a_name_says_the_file_line_of_the_first()
    {
        var generated = Library.Value.GenerateClaims("# Lib.\n\nLib.Calc.Add\n    (two = 2)\n\n    (two = 3)\n    1, two -- Add() --> 3\n");

        Assert.Equal([$"PM0628 {Path}(6,6): 'two' is already defined at 4:6; give each definition its own name"], generated.Diagnostics);
    }

    [Fact]
    public void A_claim_under_no_header_is_PM0529_at_its_line_and_column_before_the_binders_codes()
    {
        var generated = Library.Value.GenerateClaims("# Lib.\n\t2, 3 -- Add() --> 5\n  1, 1 -- Add() --> 2\nM:Lib.Calc.Ad(System.Int32,System.Int32)\n    2, 3 -- Ad() --> 5\n");

        Assert.Equal(
            [
                $"PM0529 {Path}(2,2): '2, 3 -- Add() --> 5' is under no member; put the member's name above it at the margin, such as Calc.Add",
                $"PM0529 {Path}(3,3): '1, 1 -- Add() --> 2' is under no member; put the member's name above it at the margin, such as Calc.Add",
                $"PM0523 {Path}(4,1): M:Lib.Calc.Ad(System.Int32,System.Int32) is not in the assemblies this project references; check the package reference and the documentation ID",
            ],
            generated.Diagnostics);
    }

    /// <summary>
    /// A claims file has no prose: an indented line that is neither a claim nor a definition (a mistyped arrow, a note
    /// meant as a comment) is PM0530 at its line, never a claim that silently checks nothing. The file's claims still
    /// run, and an indented # line is a comment.
    /// </summary>
    [Theory]
    [InlineData("2, 3 -> Add() -> 6")]
    [InlineData("adds two numbers")]
    [InlineData("2, 3 Add() 5")]
    public async Task A_line_that_is_no_claim_is_PM0530_at_its_line(string line)
    {
        var generated = Library.Value.GenerateClaims(Claims(line) + "\n    # a comment, indented\n    2, 3 -- Add() --> 5\n    (two = 2)\n    1, two -- Add() --> 3\n");

        Assert.Equal(
            [$"PM0530 {Path}(3,5): '{line}' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment"],
            generated.Diagnostics);
        var outcomes = await generated.RunTests();
        Assert.Equal(["Calc_Add_Claims.Line_5", "Calc_Add_Claims.Line_7"], outcomes.Keys.Order(StringComparer.Ordinal));
        Assert.All(outcomes.Values, Assert.Null);
    }

    [Theory]
    [InlineData("")]
    [InlineData("# nothing yet\n\n   \n")]
    public void A_file_with_no_members_gives_nothing(string claims)
    {
        var generated = Library.Value.GenerateClaims(claims);

        Assert.Empty(generated.Diagnostics);
        Assert.Empty(generated.Sources);
    }

    [Fact]
    public void A_file_whose_text_cant_be_read_gives_nothing()
    {
        var compilation = CSharpCompilation.Create("Lib.Tests", [], [.. DocProject.Platform.Value, Library.Value.LibraryReference], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var unreadable = new Unreadable(Path);
        var run = CSharpGeneratorDriver.Create([new ClaimGenerator().AsSourceGenerator()], [unreadable], null, new DocProject.Options(ClaimsFile.Metadata, unreadable))
            .RunGenerators(compilation, Token).GetRunResult().Results.Single();

        Assert.Null(run.Exception);
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.GeneratedSources);
    }

    [Fact]
    public void A_claims_file_not_marked_by_the_targets_is_not_read()
    {
        var compilation = CSharpCompilation.Create("Lib.Tests", [], [.. DocProject.Platform.Value, Library.Value.LibraryReference], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var unmarked = new DocProject.Text(Path, Claims("2, 3 -- Add() --> 6"));
        var run = CSharpGeneratorDriver.Create([new ClaimGenerator().AsSourceGenerator()], [unmarked], null, new DocProject.Options())
            .RunGenerators(compilation, Token).GetRunResult().Results.Single();

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.GeneratedSources);
    }

    /// <summary>
    /// Each header reads into its member, kind and claim name from the ID alone; each claim line keeps its file line and
    /// the column its text starts at, whatever the indent (spaces or a tab) and line ends; comments and blank lines are
    /// skipped, and a member's lines are one block, so a definition in it is in scope for its claims.
    /// </summary>
    [Fact]
    public void Each_header_reads_into_its_member_with_its_lines_at_their_file_positions()
    {
        const string File = "# A comment.\r\n"
            + "M:Lib.Calc.Add(System.Int32,System.Int32)\r\n"
            + "    2, 3 -- Add() --> 5\r\n"
            + "\r\n"
            + "\t1, 1 -- Add() --> two    (two = 2)\r\n"
            + "M:Lib.Box`1.#ctor(`0)\n"
            + "  Box(1) --> Box(1)\n"
            + "M:Lib.Box`1.op_Implicit(`0)~Lib.Box{`0}\n"
            + "M:Lib.Calc.Fold``2(System.Collections.Generic.IEnumerable{``1},``0)\n"
            + "P:Lib.Box`1.Count\n"
            + "M:Lib.Calc.#cctor\n"
            + "M:Top\n"
            + "P:Lib.Box`1.Item(System.Int32)\n";

        var read = ClaimsFile.Read(Path, SourceText.From(File), Token);

        Assert.Empty(read.Problems);
        Assert.Equal(
            [
                "Method Add M:Lib.Calc.Add(System.Int32,System.Int32) (2,1): [(3,5) 2, 3 -- Add() --> 5 | (5,2) 1, 1 -- Add() --> two    (two = 2)]",
                "Constructor Box M:Lib.Box`1.#ctor(`0) (6,1): [(7,3) Box(1) --> Box(1)]",
                "Operator op_Implicit M:Lib.Box`1.op_Implicit(`0)~Lib.Box{`0} (8,1): []",
                "Method Fold M:Lib.Calc.Fold``2(System.Collections.Generic.IEnumerable{``1},``0) (9,1): []",
                "Property Count P:Lib.Box`1.Count (10,1): []",
                "Constructor Calc M:Lib.Calc.#cctor (11,1): []",
                "Method Top M:Top (12,1): []",
                "Indexer this[] P:Lib.Box`1.Item(System.Int32) (13,1): []",
            ],
            read.Members.Select(static m => $"{m.Kind} {m.Name} {m.DocId} ({m.Spot.Line},{m.Spot.Column}): [{string.Join(" | ", m.Blocks.Single().Lines.Select(static l => $"({l.Spot.Line},{l.Spot.Column}) {l.Text}"))}]"));
        Assert.All(read.Members, static member => Assert.Equal(Path, member.Spot.Path));
        Assert.All(read.Members, static member => Assert.Null(member.Blocks.Single().Lang));
    }

    /// <summary>
    /// For any text, reading never throws, and every position it gives indexes back to the text it read: a member's
    /// spot is its header line at the margin, and each claim line's and problem's spot is where its text starts.
    /// </summary>
    [Fact]
    public void Reading_any_text_never_throws_and_every_spot_indexes_its_text()
    {
        string[] pieces = ["M:", "P:", "T:", "F:", "x", "#", " ", "\t", "\n", "\r\n", "\r", "(", ")", "`", "#ctor", ".", "--> 1", "Lib", "\u2028", "\u0085"];
        var piece = Gen.Int[0, pieces.Length - 1].Select(i => pieces[i]);
        Gen.String[Gen.Char, 0, 3].SelectMany(noise => piece.Array[0, 24].Select(parts => string.Concat(parts) + noise)).Sample(static file =>
        {
            var text = SourceText.From(file);
            var read = ClaimsFile.Read(Path, text, Token);
            string At(SourceSpot spot) => text.Lines[spot.Line - 1].ToString().Substring(spot.Column - 1);

            Assert.All(read.Members, member => Assert.Equal(member.DocId, At(member.Spot).TrimEnd()));
            Assert.All(read.Members.SelectMany(static m => m.Blocks.Single().Lines), line => Assert.StartsWith(line.Text, At(line.Spot), StringComparison.Ordinal));
            Assert.All(read.Problems, problem => Assert.False(string.IsNullOrWhiteSpace(At(problem.Spot))));
        });
    }

    [Fact]
    public void The_same_text_read_again_is_an_equal_value()
    {
        var text = Claims("2, 3 -- Add() --> 5") + "\nT:Lib.Calc\n";

        Assert.Equal(ClaimsFile.Read(Path, SourceText.From(text), Token), ClaimsFile.Read(Path, SourceText.From(text), Token));
        Assert.NotEqual(ClaimsFile.Read(Path, SourceText.From(text), Token), ClaimsFile.Read("/other.claims", SourceText.From(text), Token));
    }

    [Fact]
    public void Reading_stops_when_cancelled()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        _ = Assert.Throws<OperationCanceledException>(() => ClaimsFile.Read(Path, SourceText.From(Claims("2, 3 -- Add() --> 5")), cancelled.Token));
    }

    [Fact]
    public void A_member_no_referenced_assembly_has_is_PM0523_at_its_header_when_bound_directly()
    {
        var compilation = CSharpCompilation.Create("Lib.Tests", [], DocProject.Platform.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var header = new SourceSpot(Path, 2, 1);
        var line = new DocLine("2, 3 -- Ad() --> 5", "2, 3 -- Ad() --> 5", new SourceSpot(Path, 3, 5));
        var member = new DocMember("M:Lib.Calc.Ad(System.Int32,System.Int32)", DocMemberKind.Method, "Ad", header, EquatableArray.Of(new DocBlock(null, EquatableArray.Of(line))));

        var result = ClaimBinder.Bind(compilation, [member], [], [], false, Token);

        Assert.Equal(
            [new ClaimDiagnostic("PM0523", "M:Lib.Calc.Ad(System.Int32,System.Int32) is not in the assemblies this project references; check the package reference and the documentation ID", header)],
            result.Diagnostics);
        Assert.Empty(result.Tests);
    }

    /// <summary>
    /// A <c>.claims</c> file is its own pipeline input: an edit to one file reads that file again and no other, and the
    /// output that adds the tests reruns only when they change.
    /// </summary>
    [Fact]
    public void An_edit_to_one_claims_file_reads_only_that_file_again()
    {
        var (driver, files) = WarmFiles();

        var run = driver.ReplaceAdditionalText(files[0], new DocProject.Text(AddPath, AddClaims.Replace(" 5", " 5.0", StringComparison.Ordinal)))
            .RunGenerators(files.Compilation, Token).GetRunResult().Results.Single();

        Assert.Equal([(AddPath, IncrementalStepRunReason.Modified), (TwicePath, IncrementalStepRunReason.Cached)], Reads(run));
        Assert.Equal([IncrementalStepRunReason.Modified], Outputs(run));
    }

    [Fact]
    public void An_edit_to_the_test_projects_code_reads_no_claims_file_again()
    {
        var (driver, files) = WarmFiles();
        var tree = files.Compilation.SyntaxTrees.Single();

        var run = driver.RunGenerators(files.Compilation.ReplaceSyntaxTree(tree, tree.WithChangedText(SourceText.From(Helper.Replace("=> 1;", "=> 2;", StringComparison.Ordinal)))), Token)
            .GetRunResult().Results.Single();

        Assert.Equal([(AddPath, IncrementalStepRunReason.Cached), (TwicePath, IncrementalStepRunReason.Cached)], Reads(run));
        Assert.Equal([IncrementalStepRunReason.Cached], Outputs(run));
    }

    [Fact]
    public void An_edit_that_leaves_a_files_members_equal_adds_no_test_again()
    {
        var (driver, files) = WarmFiles();

        var run = driver.ReplaceAdditionalText(files[0], new DocProject.Text(AddPath, AddClaims.Replace("--> 5\n", "--> 5   \n\n", StringComparison.Ordinal)))
            .RunGenerators(files.Compilation, Token).GetRunResult().Results.Single();

        // The text changed, so the file is read again; its members are equal, so the read is Unchanged and nothing after it reruns.
        Assert.Equal([(AddPath, IncrementalStepRunReason.Unchanged), (TwicePath, IncrementalStepRunReason.Cached)], Reads(run));
        Assert.Equal([IncrementalStepRunReason.Cached], Outputs(run));
    }

    private const string AddPath = "/tests/claims/add.claims";

    private const string TwicePath = "/tests/claims/twice.claims";

    private const string AddClaims = "M:Lib.Calc.Add(System.Int32,System.Int32)\n    2, 3 -- Add() --> 5\n";

    private const string TwiceClaims = "M:Lib.Calc.Add(System.Int32,System.Int32)\n    1, 1 -- Add() --> 2\n";

    private const string Helper = """
        namespace Lib.Tests;

        public static class Helper
        {
            public static int Value() => 1;
        }
        """;

    /// <summary>A driver, tracking steps, that has run once over a test project with two <c>.claims</c> files.</summary>
    private static (GeneratorDriver Driver, Forwarded Files) WarmFiles()
    {
        var parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create(
            "Lib.Tests",
            [CSharpSyntaxTree.ParseText(Helper, parse, "/tests/Helper.cs", cancellationToken: Token)],
            [.. DocProject.Platform.Value, Library.Value.LibraryReference],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        AdditionalText[] files = [new DocProject.Text(AddPath, AddClaims), new DocProject.Text(TwicePath, TwiceClaims)];
        var driver = CSharpGeneratorDriver.Create(
                [new ClaimGenerator().AsSourceGenerator()],
                files,
                parse,
                new DocProject.Options(ClaimsFile.Metadata, files),
                new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation, Token);
        var first = driver.GetRunResult().Results.Single();
        Assert.Empty(first.Diagnostics);
        Assert.Equal(2, first.GeneratedSources.Length);
        return (driver, new Forwarded(compilation, files));
    }

    /// <summary>Each <c>.claims</c> file's read, by path, with why it ran.</summary>
    private static List<(string Path, IncrementalStepRunReason Reason)> Reads(GeneratorRunResult run) =>
    [
        .. run.TrackedSteps[TrackingNames.ClaimsFiles]
            .Select(static step => (((AdditionalText)((ValueTuple<AdditionalText, Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider>)step.Inputs[0].Source.Outputs[step.Inputs[0].OutputIndex].Value).Item1).Path, step.Outputs.Single().Reason))
            .OrderBy(static read => read.Item1, StringComparer.Ordinal),
    ];

    /// <summary>Why the output that adds the tests ran.</summary>
    private static List<IncrementalStepRunReason> Outputs(GeneratorRunResult run) =>
        [.. run.TrackedOutputSteps["ImplementationSourceOutput"].SelectMany(static step => step.Outputs).Select(static output => output.Reason)];

    /// <summary>The test project's compilation and its forwarded <c>.claims</c> files.</summary>
    private sealed record Forwarded(Compilation Compilation, AdditionalText[] Files)
    {
        public AdditionalText this[int index] => Files[index];
    }

    /// <summary>A forwarded file whose text the compiler could not read.</summary>
    private sealed class Unreadable(string path) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText? GetText(CancellationToken cancellationToken = default) => null;
    }
}
