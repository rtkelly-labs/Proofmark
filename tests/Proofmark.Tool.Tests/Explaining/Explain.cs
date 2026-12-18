using Proofmark.Tool.Claims;
using Proofmark.Tool.Commands;
using Proofmark.Tool.Explaining;
using Proofmark.Tool.Optimising;
using Xunit;

namespace Proofmark.Tool.Tests.Explaining;

/// <summary>
/// <c>proofmark explain</c>: a code's catalogue entry, read from the embedded docs/12-errors.md; and what a line of a
/// <c>.claims</c> file is, its parts, its overloads, and what its compiled test binds.
/// </summary>
public sealed class Explain
{
    // A preamble (1–3, a claim under no member at 3), Add's block (5–9: a claim, a definition, prose, a claim with every
    // part), a generic member (11), a doc-ID constructor (14), a header that does not parse (17), an operator (20), a
    // constructor by its type alone (23), a property by doc ID (25) and a member a type inherits (27).
    private const string Claims = """
        # Calc's claims
        using Lib.Text
            1 --> 1

        Lib.Calc.Add(int, int)
            Add(1, 2) --> 3
            (two = 2)
            adds two numbers
            seed: 1, 2 -- Add(f) --> 3    given g() == 2    (f not called)

        Lib.Calc.Of
            Of(1) --> [1]

        M:Lib.Calc.#ctor(System.Int32)
            Calc(1) --> runs

        Lib.Calc.Bad(
            1 --> 1

        Lib.Money.operator +(Money, Money)
            Money(1) + Money(2) --> Money(3)

        Calc(_)
            Calc(1) --> runs
        P:Lib.Calc.Pi
            Pi --> 3
        Lib.Derived.Run
            Run() --> runs
        """;

    private const string Docs = """
        <doc><members>
        <member name="M:Lib.Calc.Add(System.Int32,System.Int32)" />
        <member name="M:Lib.Calc.Add(System.String,System.Int32)" />
        <member name="M:Lib.Calc.Add(System.Int32,System.Int32,System.Int32)" />
        <member name="M:Lib.Calc.#ctor(System.Int32)" />
        </members></doc>
        """;

    // ── Codes ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_code_gives_its_section_its_examples_and_messages_and_its_pages()
    {
        using var tool = new ToolHarness();

        Assert.Equal(0, await tool.Run("explain", "pm0521"));

        Assert.Equal(
            """
            PM0521: Claims bound to their members (PM0520–PM0534)
              Build errors at a claim's line (Proofmark.Testing); a refused claim is left out of the tests, so no CSxxxx reaches the user. Examples document static int Add(int a, int b) in Calc.
              example    Some(1), registered by Tags and Others
              message    'Some' is registered by Tags and Others; write Lib.Tags.Some or Lib.Others.Some, or register only one of them
              see        Claims files (docs/04-claims-files.md), Names (docs/05-names.md), Outcomes (docs/06-outcomes.md), Binding (docs/07-binding.md)

            """,
            tool.Out);
    }

    [Fact]
    public async Task A_code_the_catalogue_does_not_list_says_so_with_exit_code_1()
    {
        using var tool = new ToolHarness();

        Assert.Equal(1, await tool.Run("explain", "PM9999"));

        Assert.Equal("PM9999 is no code the catalogue (docs/12-errors.md) lists\n", tool.Out);
    }

    [Fact]
    public void Every_code_the_catalogue_lists_explains_with_each_of_its_messages()
    {
        var codes = Catalogue.Codes.ToList();

        Assert.True(codes.Count > 100);
        Assert.All(codes, code =>
        {
            var entry = Catalogue.Find(code)!;
            Assert.NotEmpty(entry.Rows);
            Assert.All(entry.Rows, row => Assert.DoesNotContain('`', row.Message));
            Assert.StartsWith($"{code}: ", ExplainCommand.Describe(entry).First(), StringComparison.Ordinal);
        });
        Assert.Equal("| a |⏎| b | c |", Catalogue.Find("PM0612")!.Rows[0].Example);
    }

    [Fact]
    public void The_catalogue_is_read_as_its_tables_with_each_code_s_pages_from_its_range()
    {
        var entries = Catalogue.Read("""
            # Errors

            | Range | Area | Page |
            |---|---|---|
            | PM01xx–PM02xx | syntax | [Syntax](./10-cel.md), [More](./11-more.md) |
            | PM0300 | one | |

            ## Syntax (PM01xx)

            What the examples assume,
            over two lines.

            | Code | Example | Message |
            |---|---|---|
            | PM0101 | `a \| b` | `'\|' is no operator` |
            | PM0101 | `c` | [see](./x.md) |
            | PM01 |

            A note after the table.

            ## Others

            | Code | Example | Message |
            |---|---|---|
            | PM0300 | x | y |
            """);

        Assert.Equal(["PM0101", "PM0300"], entries.Keys.Order(StringComparer.Ordinal));
        var syntax = entries["PM0101"];
        Assert.Equal(("Syntax (PM01xx)", "What the examples assume, over two lines."), (syntax.Section, syntax.LeadIn));
        Assert.Equal([("a | b", "'|' is no operator"), ("c", "see")], syntax.Rows);
        Assert.Equal(["Syntax (docs/10-cel.md)", "More (docs/11-more.md)"], syntax.Pages);
        Assert.Equal(
            ["PM0300: Others", "  example    x", "  message    y"],
            ExplainCommand.Describe(entries["PM0300"]));
    }

    // ── Lines ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, "a comment")]
    [InlineData(2, "imports Lib.Text")]
    [InlineData(4, "a blank line")]
    [InlineData(5, """
        the header of 4 lines, naming Lib.Calc.Add(int, int)
          overloads  M:Lib.Calc.Add(System.Int32,System.Int32)   (the header names it)
                     M:Lib.Calc.Add(System.String,System.Int32)
                     M:Lib.Calc.Add(System.Int32,System.Int32,System.Int32)
        """)]
    [InlineData(11, "the header of 1 line, naming Lib.Calc.Of")]
    [InlineData(17, """
        the header of 1 line, naming Lib.Calc.Bad(
          error PM0529: 'Lib.Calc.Bad(' is not a member's name: a type is missing at the end (parsed, not bound)
        """)]
    [InlineData(25, "the header of 1 line, naming P:Lib.Calc.Pi")]
    [InlineData(7, """
        defines two
          value      2
        """)]
    [InlineData(9, """
        a claim on Lib.Calc.Add(int, int)
          given      g() == 2
          inputs     seed: 1, 2
          call       Add(f)
          outcome    3
          note       (f not called)
          overloads  M:Lib.Calc.Add(System.Int32,System.Int32)   (the header names it)
                     M:Lib.Calc.Add(System.String,System.Int32)
                     M:Lib.Calc.Add(System.Int32,System.Int32,System.Int32)
          binds      not known: --no-build
        """)]
    [InlineData(15, """
        a claim on M:Lib.Calc.#ctor(System.Int32)
          call       Calc(1)
          outcome    runs
          overloads  M:Lib.Calc.#ctor(System.Int32)
          binds      not known: --no-build
        """)]
    [InlineData(3, """
        a line under no member
          call       1
          outcome    1
          error PM0529: '1 --> 1' is under no member; put the member's name above it at the margin, such as Calc.Add (parsed, not bound)
        """)]
    [InlineData(8, """
        prose, which a claims file can't hold
          error PM0530: 'adds two numbers' is not a claim, and a claims file has no prose; write a claim with its arrows, such as 2, 3 -- Add() --> 5, a definition such as (two = 2), or a # comment (parsed, not bound)
        """)]
    public async Task Without_a_build_a_line_is_what_it_parses_as(int line, string expected)
    {
        using var tool = Project(out var claims);

        Assert.Equal(0, await tool.Run("explain", $"{claims}:{line}", "--no-build", "--docs", "Lib.xml"));

        Assert.Equal($"{tool.Context.Show(claims)}:{line}: {expected}\n", tool.Out);
        Assert.Empty(tool.Facts.Requests);
    }

    [Theory]
    [InlineData(6, """
        a claim on Lib.Calc.Add(int, int)
          call       Add(1, 2)
          outcome    3
          binds      Lib.Calc::Add(System.Int32, System.Int32):System.Int32
          also       System.Int32
                     Lib.Calc::Zero:System.Int32
          error PM0521: at the line
        """)]
    [InlineData(12, """
        a claim on Lib.Calc.Of
          call       Of(1)
          outcome    [1]
          binds      Lib.Calc::Of`2(!!0, !!1):!!1<System.Collections.Generic.Dictionary`2<System.Int32, System.String>, System.String>
                     Lib.Calc::Of(System.Collections.Generic.List`1<System.Int32>):System.Int32
          inferred   !!0 = System.Collections.Generic.Dictionary`2<System.Int32, System.String>, !!1 = System.String
        """)]
    [InlineData(15, """
        a claim on M:Lib.Calc.#ctor(System.Int32)
          call       Calc(1)
          outcome    runs
          binds      Lib.Calc::.ctor(System.Int32):System.Void
        """)]
    [InlineData(18, """
        a claim on Lib.Calc.Bad(
          call       1
          outcome    1
          binds      no call to the header's member
          also       System.Int32
        """)]
    [InlineData(21, """
        a claim on Lib.Money.operator +(Money, Money)
          call       Money(1) + Money(2)
          outcome    Money(3)
          binds      Lib.Money::op_Addition(Lib.Money, Lib.Money):Lib.Money
          also       Lib.Outer+Inner::Go():System.Void
        """)]
    [InlineData(24, """
        a claim on Calc(_)
          call       Calc(1)
          outcome    runs
          binds      Lib.Calc::.ctor(System.Int32):System.Void
        """)]
    [InlineData(26, """
        a claim on P:Lib.Calc.Pi
          call       Pi
          outcome    3
          binds      Lib.Calc::get_Pi():System.Double
        """)]
    [InlineData(28, """
        a claim on Lib.Derived.Run
          call       Run()
          outcome    runs
          binds      Lib.Base::Run():System.Void
        """)]
    [InlineData(1, "a comment")]
    public async Task With_a_build_a_claim_shows_what_its_compiled_test_binds(int line, string expected)
    {
        using var tool = Project(out var claims);
        tool.Facts.Answer = request => new FactsResult(
            true,
            [
                new ToolDiagnostic(claims, 6, 5, ToolDiagnostic.Error, "PM0521", "at the line", Bound: true),
                new ToolDiagnostic(claims, 7, 5, ToolDiagnostic.Error, "PM0521", "at another line", Bound: true),
                new ToolDiagnostic("other.claims", 6, 5, ToolDiagnostic.Error, "PM0521", "in another file", Bound: true),
            ],
            new Dictionary<(string, int), IReadOnlyList<string>>
            {
                [(claims, 6)] =
                [
                    "Lib.Calc::Add(System.Int32, System.Int32):System.Int32", "ldc 1", "ldstr \"Add(1, 2)\"", "ldnull",
                    "Proofmark.Testing.ClaimTiming::Start(System.String, System.Int32):System.IDisposable", "System.Int32", "System.Int32",
                    "Lib.Calc::Zero:System.Int32",
                ],
                [(claims, 12)] =
                [
                    "Lib.Calc::Of`2(!!0, !!1):!!1<System.Collections.Generic.Dictionary`2<System.Int32, System.String>, System.String>",
                    "Lib.Calc::Of(System.Collections.Generic.List`1<System.Int32>):System.Int32",
                ],
                [(claims, 15)] = ["Lib.Calc::.ctor(System.Int32):System.Void"],
                [(claims, 18)] = ["System.Int32"],
                [(claims, 21)] = ["Lib.Money::op_Addition(Lib.Money, Lib.Money):Lib.Money", "Lib.Outer+Inner::Go():System.Void"],
                [(claims, 24)] = ["Lib.Calc::.ctor(System.Int32):System.Void"],
                [(claims, 26)] = ["Lib.Calc::get_Pi():System.Double"],
                [(claims, 28)] = ["Lib.Base::Run():System.Void"],
            });

        Assert.Equal(0, await tool.Run("explain", $"{claims}:{line}:5", "-c", "Debug", "-f", "net10.0", "-p:X=1"));

        Assert.Equal($"{tool.Context.Show(claims)}:{line}: {expected}\n", tool.Out);
        var request = Assert.Single(tool.Facts.Requests);
        Assert.Equal(("Debug", "net10.0"), (request.Configuration, request.Framework));
        Assert.Equal(["X=1"], request.Properties);
        Assert.Empty(request.Texts);
    }

    [Theory]
    [InlineData(true, "nothing: no test runs this line")]
    [InlineData(false, "nothing: the project does not build")]
    public async Task A_claim_with_no_compiled_test_binds_nothing(bool succeeded, string binds)
    {
        using var tool = Project(out var claims);
        tool.Facts.Answer = _ => new FactsResult(succeeded, [], new Dictionary<(string, int), IReadOnlyList<string>>());

        Assert.Equal(0, await tool.Run("explain", $"{claims}:6"));

        Assert.EndsWith($"  binds      {binds}\n", tool.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_under_no_project_is_parsed_not_bound()
    {
        using var tool = new ToolHarness();
        var loose = tool.Write("loose.claims", "\uFEFFLib.Calc.Add\n    Add(1, 2) --> 3\n");

        Assert.Equal(0, await tool.Run("explain", $"{loose}:2"));

        Assert.EndsWith("  binds      not known: no project builds this file\n", tool.Out, StringComparison.Ordinal);
        Assert.Empty(tool.Facts.Requests);
    }

    [Theory]
    [InlineData("Lib.Calc.Add", 2, "the file has 1 line")]
    [InlineData("Lib.Calc.Add\n    Add(1, 2) --> 3", 9, "the file has 2 lines")]
    public async Task A_line_the_file_does_not_have_gives_exit_code_1(string text, int line, string expected)
    {
        using var tool = new ToolHarness();
        var file = tool.Write("a.claims", text);

        Assert.Equal(1, await tool.Run("explain", $"{file}:{line}"));

        Assert.Equal($"{tool.Context.Show(file)}:{line}: {expected}\n", tool.Out);
    }

    // ── Usage ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("name one code (PMxxxx) or one file:line")]
    [InlineData("name one code (PMxxxx) or one file:line", "PM0521", "PM0522")]
    [InlineData("missing.xml is no file", "PM0521", "--docs", "missing.xml")]
    [InlineData("'--bogus' is no option of this command", "PM0521", "--bogus")]
    [InlineData("'a.claims' is no code (PMxxxx) and no file:line", "a.claims")]
    [InlineData("'a.claims:0' is no code (PMxxxx) and no file:line", "a.claims:0")]
    [InlineData("'a.claims:' is no code (PMxxxx) and no file:line", "a.claims:")]
    [InlineData("'12' is no code (PMxxxx) and no file:line", "12")]
    [InlineData("'a.claims:99999999999' is no code (PMxxxx) and no file:line", "a.claims:99999999999")]
    [InlineData("explain reads a line of a .claims file; check gives a .cs file's or a page's codes", "a.cs:3")]
    [InlineData("explain reads a line of a .claims file; check gives a .cs file's or a page's codes", "a.claims:3:5:7")]
    [InlineData("missing.claims is no file or directory", "missing.claims:3")]
    public async Task A_usage_error_names_the_mistake_with_exit_code_2(string error, params string[] args)
    {
        using var tool = new ToolHarness();

        Assert.Equal(2, await tool.Run(["explain", .. args]));

        Assert.StartsWith($"proofmark: {error}\n", tool.Error, StringComparison.Ordinal);
        Assert.Contains(ExplainCommand.Help, tool.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("explain", "--help")]
    [InlineData("help", "explain")]
    public async Task Help_shows_explain_s_options(params string[] args)
    {
        using var tool = new ToolHarness();

        Assert.Equal(0, await tool.Run(args));

        Assert.Equal(ExplainCommand.Help + "\n", tool.Out);
    }

    private static ToolHarness Project(out string claims)
    {
        var tool = new ToolHarness();
        _ = tool.Write("Lib.Tests/Lib.Tests.csproj", "<Project />");
        _ = tool.Write("Lib.xml", Docs);
        claims = tool.Write("Lib.Tests/claims/lib.claims", Claims);
        return tool;
    }
}
