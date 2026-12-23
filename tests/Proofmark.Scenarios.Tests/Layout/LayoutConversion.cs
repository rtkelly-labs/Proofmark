using CsCheck;
using Proofmark.Expressions;
using Proofmark.Scenarios.Tests.Model;
using Xunit;

namespace Proofmark.Scenarios.Tests.Layout;

/// <summary>One-line → Gherkin → one-line loses nothing (a CsCheck law); what one layout can't hold is refused.</summary>
public sealed class LayoutConversion
{
    [Fact]
    public void One_line_to_Gherkin_to_one_line_loses_nothing() => ClaimLines.Lines.Sample(static line =>
    {
        var claim = Assert.IsType<Claim>(Parsed(line));

        Assert.True(ClaimPrinter.TryPrintFeature("Law", [claim], out var feature), line);
        var result = ScenarioParser.Parse(feature, TestContext.Current.CancellationToken);
        Assert.True(result.Diagnostics.Count == 0, feature + "\n" + string.Join("\n", result.Diagnostics));
        var back = Assert.Single(result.Claims);
        Assert.Equal(Meaning.Of(claim), Meaning.Of(back));
        Assert.True(ClaimPrinter.TryPrintLine(back, out var printed), feature);
        Assert.Equal(line, printed);
    });

    [Fact]
    public void Both_spellings_of_the_arrows_read_as_the_same_claim_and_print_in_ASCII() => ClaimLines.Spellings.Sample(static lines =>
    {
        var ascii = ClaimParser.ParseLine(lines.Ascii, new Position(1, 1));
        var unicode = ClaimParser.ParseLine(lines.Unicode, new Position(1, 1));

        Assert.Equal(Meaning.Of(Assert.IsType<Claim>(ascii.Line)), Meaning.Of(Assert.IsType<Claim>(unicode.Line)));
        Assert.Equal(ascii.Diagnostics.Select(static d => d.Render()), unicode.Diagnostics.Select(static d => d.Render()));
        Assert.True(ClaimPrinter.TryPrintLine((Claim)unicode.Line!, out var printed), lines.Unicode);
        Assert.Equal(lines.Ascii, printed);
    });

    [Theory]
    [InlineData(
        "semd:-- 1, xs -- Fold(f) --> 6    given g() == 2    igven h(1) --> 6    given g() == 2    igven h(1) --> Ok  ",
        "semd:-- 1, xs -- Fold(f) --> 6    given g() == 2    given g() == 2    igven h(1) --> 6    igven h(1) --> Ok")]
    [InlineData(
        "seed:-- xs --throw -- old(f) --> 7    n g      n''''''''''''-> '",
        "seed:-- xs --throw -- old(f) --> 7    n g    n''''''''''''-> '")]
    [InlineData("a,-- xs -- f(a) --> 1", "a,-- xs -- f(a) --> 1")]
    [InlineData("a, --xs -- f(a) --> 1", "a, --xs -- f(a) --> 1")]
    public void An_input_that_starts_with_dashes_keeps_them_off_the_arrow_in_both_layouts(string line, string printed)
    {
        var claim = Assert.IsType<Claim>(Parsed(line));

        Assert.True(ClaimPrinter.TryPrintFeature("Fuzz", [claim], out var feature), line);
        var result = ScenarioParser.Parse(feature, TestContext.Current.CancellationToken);
        Assert.True(result.Diagnostics.Count == 0, feature + "\n" + string.Join("\n", result.Diagnostics));
        var back = Assert.Single(result.Claims);
        Assert.Equal(Meaning.Of(claim with { Notes = [.. claim.Notes.OfType<NotCalledNote>(), .. claim.Notes.OfType<ProseNote>()] }), Meaning.Of(back));
        Assert.True(ClaimPrinter.TryPrintLine(claim, out var written), line);
        Assert.Equal(printed, written);
    }

    [Fact]
    public void A_line_prints_back_with_its_givens_before_its_notes()
    {
        var claim = Assert.IsType<Claim>(Parsed("f() ──▶ 1    (g not called)    given h() == 1    in order"));

        Assert.True(ClaimPrinter.TryPrintLine(claim, out var line));

        Assert.Equal("f() --> 1    given h() == 1    (g not called)    in order", line);
    }

    [Fact]
    public void A_scenario_prints_as_Gherkin_steps()
    {
        var claim = Assert.IsType<Claim>(Parsed("seed: 1, xs ── Fold(f) ──▶ 6    given g() == 1    given h(1) ──▶ Ok    (f not called)    in order"));

        Assert.True(ClaimPrinter.TryPrintScenario(claim, out var scenario));

        Assert.Equal(
            "  Scenario: Fold(f)\n    in order\n    Given g() == 1\n    And h(1) --> Ok\n    When seed: 1, xs -- Fold(f)\n    Then 6\n    And f not called\n",
            scenario);
    }

    [Fact]
    public void An_outline_prints_its_examples_with_cells_escaped()
    {
        const string Feature = """
            Feature: f
              Scenario Outline: adds
                When Add(<a>)
                Then <a>
                Then 2

                @t
                Examples: small
                  | a      |
                  | '\|'   |
                  | '\\\\' |
                  | '''a\nb''' |

                Examples:
                  | a |
            """;
        var claim = Assert.Single(ScenarioParser.Parse(Feature, TestContext.Current.CancellationToken).Claims);

        Assert.True(ClaimPrinter.TryPrintScenario(claim, out var scenario));

        Assert.Equal(
            """
              Scenario Outline: adds
                When Add(<a>)
                Then <a>
                And 2

                Examples: small
                  | a |
                  | '\|' |
                  | '\\\\' |
                  | '''a\nb''' |

                Examples:
                  | a |

            """.Replace("\r", "", StringComparison.Ordinal),
            scenario);
        Assert.False(ClaimPrinter.TryPrintLine(claim, out var line));
        Assert.Equal(string.Empty, line);
    }

    [Theory]
    [InlineData("Then 1\n    Then 2")]
    [InlineData("Then 1 ==    1")]
    [InlineData("Then f(\"a    b\")", true)]
    [InlineData("Then f(1,    2)", true)]
    public void A_claim_that_one_line_cant_hold_is_not_printed_as_one(string then, bool fits = false)
    {
        var claim = Assert.Single(ScenarioParser.Parse($"Feature: f\n  Scenario: s\n    When f()\n    {then}\n", TestContext.Current.CancellationToken).Claims);

        Assert.Equal(fits, ClaimPrinter.TryPrintLine(claim, out _) && claim.Then.Count == 1);
    }

    [Fact]
    public void An_outline_is_not_printed_as_one_line()
    {
        var claim = Assert.Single(ScenarioParser.Parse("Feature: f\n  Scenario Outline: s\n    When f(<a>)\n    Then 1\n    Examples:\n      | a |\n      | 1 |\n", TestContext.Current.CancellationToken).Claims);

        Assert.False(ClaimPrinter.TryPrintLine(claim, out _));
    }

    [Theory]
    [InlineData("given up early")]
    [InlineData("given")]
    [InlineData("(log not called)")]
    [InlineData("(log(1) runs)")]
    [InlineData("(await it)")]
    [InlineData("a    b")]
    [InlineData("it's    split")]
    public void Prose_that_would_read_back_as_something_else_is_not_printed_as_one_line(string prose)
    {
        var claim = Assert.Single(ScenarioParser.Parse($"Feature: f\n  Scenario: s\n    {prose}\n    When f()\n    Then 1\n", TestContext.Current.CancellationToken).Claims);

        Assert.False(ClaimPrinter.TryPrintLine(claim, out _));
    }

    /// <summary>
    /// Found by fuzzing: a line splits only outside brackets and strings, so a note that leaves one open joined the
    /// next piece when read back. A line is printed only when it reads back as the same pieces.
    /// </summary>
    [Theory]
    [InlineData("[every failure", "kept", false)]
    [InlineData("(an aside", "kept", false)]
    [InlineData("\"", "it said \"no\"", false)]
    [InlineData("kept", "[every failure", true)]
    [InlineData("[every] failure", "kept", true)]
    [InlineData("it's fine", "it's kept", false)]
    [InlineData("it's fine", "kept", true)]
    public void Prose_that_would_join_the_next_note_is_not_printed_as_one_line(string first, string second, bool fits)
    {
        var claim = Assert.Single(ScenarioParser.Parse($"Feature: f\n  Scenario: s\n    {first}\n    {second}\n    When f()\n    Then 1\n", TestContext.Current.CancellationToken).Claims);

        Assert.Equal(fits, ClaimPrinter.TryPrintLine(claim, out var line));
        Assert.Equal(fits ? $"f() --> 1    {first}    {second}" : string.Empty, line);
    }

    /// <summary>Found by fuzzing: a non-breaking space at the end of a comment is trimmed from a Gherkin step.</summary>
    [Theory]
    [InlineData("f() ──▶ 1 // one\u00A0")]
    [InlineData("f() ──▶ 1    given g() // ready\u00A0")]
    [InlineData("f() ──▶ 1    (g // twice\u00A0 not called)")]
    public void A_step_that_Gherkin_would_trim_is_not_printed_as_a_scenario(string line)
    {
        var claim = Assert.IsType<Claim>(Parsed(line));

        Assert.False(ClaimPrinter.TryPrintScenario(claim, out var scenario));
        Assert.Equal(string.Empty, scenario);
    }

    [Fact]
    public void Notes_split_by_a_carriage_return_are_not_printed_as_one_line()
    {
        var claim = Assert.IsType<Claim>(Parsed("f() ──▶ 1    a \"\r    b\""));

        Assert.Equal(["a \"", "b\""], claim.Notes.Select(static note => note.Text.Text));
        Assert.False(ClaimPrinter.TryPrintLine(claim, out _));
    }

    [Fact]
    public void A_claim_whose_line_would_hide_the_arrow_is_not_printed_as_one_line()
    {
        var claim = Assert.IsType<Claim>(Parsed("f() ──▶ 1"));
        var open = claim with { When = claim.When with { Operation = claim.When.Operation with { Text = "f(" } } };

        Assert.False(ClaimPrinter.TryPrintLine(open, out var line));
        Assert.Equal(string.Empty, line);
    }

    [Theory]
    [InlineData("givens are kept", true)]
    [InlineData("(an aside)", true)]
    [InlineData("(log not called", true)]
    [InlineData("it runs)", true)]
    public void Prose_that_reads_back_as_itself_is_printed_as_one_line(string prose, bool fits)
    {
        var claim = Assert.Single(ScenarioParser.Parse($"Feature: f\n  Scenario: s\n    {prose}\n    When f()\n    Then 1\n", TestContext.Current.CancellationToken).Claims);

        Assert.Equal(fits, ClaimPrinter.TryPrintLine(claim, out var line));
        Assert.Equal($"f() --> 1    {prose}", line);
    }

    [Theory]
    [InlineData("Given x")]
    [InlineData("# not a comment")]
    [InlineData("| a |")]
    [InlineData("@tag")]
    [InlineData("Examples: e")]
    [InlineData("When x")]
    [InlineData("Then x")]
    [InlineData("And x")]
    [InlineData("But x")]
    [InlineData("* x")]
    [InlineData("Feature: x")]
    [InlineData("Business Need: x")]
    [InlineData("Ability: x")]
    [InlineData("Rule: x")]
    [InlineData("Background: x")]
    [InlineData("Example: x")]
    [InlineData("Scenario: x")]
    [InlineData("Scenario Outline: x")]
    [InlineData("Scenario Template: x")]
    [InlineData("Scenarios: x")]
    [InlineData("\"\"\" x")]
    [InlineData("``` x")]
    public void Prose_that_would_read_as_Gherkin_is_not_printed_as_a_scenario(string prose)
    {
        var claim = Assert.IsType<Claim>(Parsed("f() ──▶ 1    " + prose));

        Assert.False(ClaimPrinter.TryPrintScenario(claim, out var scenario));
        Assert.False(ClaimPrinter.TryPrintFeature("f", [claim], out var feature));
        Assert.Equal((string.Empty, string.Empty), (scenario, feature));
    }

    /// <summary>Found by fuzzing: Gherkin trims a description line, so a non-breaking space at either end was lost.</summary>
    [Theory]
    [InlineData("\u00A0")]
    [InlineData("\u00A0Given x")]
    [InlineData("\u00A0# x")]
    [InlineData("x\u00A0")]
    public void Prose_that_Gherkin_would_trim_is_not_printed_as_a_scenario(string prose)
    {
        var claim = Assert.IsType<Claim>(Parsed("f() ──▶ 1    " + prose));

        Assert.Equal(prose, Assert.IsType<ProseNote>(Assert.Single(claim.Notes)).Text.Text);
        Assert.False(ClaimPrinter.TryPrintScenario(claim, out var scenario));
        Assert.False(ClaimPrinter.TryPrintFeature("f", [claim], out var feature));
        Assert.Equal((string.Empty, string.Empty), (scenario, feature));
    }

    [Fact]
    public void A_feature_holds_one_scenario_per_claim()
    {
        Claim[] claims = [Assert.IsType<Claim>(Parsed("f() ──▶ 1")), Assert.IsType<Claim>(Parsed("x ── g(x) ──▶ 2    in order"))];

        Assert.True(ClaimPrinter.TryPrintFeature("Pair", claims, out var feature));

        Assert.Equal(
            "Feature: Pair\n\n  Scenario: f()\n    When f()\n    Then 1\n\n  Scenario: g(x)\n    in order\n    When x -- g(x)\n    Then 2\n",
            feature);
    }

    [Fact]
    public void A_given_resolved_from_a_definition_prints_with_its_name_and_reads_back()
    {
        var block = ClaimParser.ParseBlock("(big = Limit() == 100)\n2 ── Map(x => x + 1) ──▶ 3    given big", new Position(1, 1), TestContext.Current.CancellationToken);
        var claim = Assert.Single(block.Claims);

        Assert.True(ClaimPrinter.TryPrintLine(claim, out var line));
        Assert.True(ClaimPrinter.TryPrintScenario(claim, out var scenario));

        Assert.Equal("2 -- Map(x => x + 1) --> 3    given (big = Limit() == 100)", line);
        Assert.Equal("  Scenario: Map(x => x + 1)\n    Given (big = Limit() == 100)\n    When 2 -- Map(x => x + 1)\n    Then 3\n", scenario);
        Assert.Equal(Meaning.Of(claim), Meaning.Of(Assert.IsType<Claim>(Parsed(line))));
        Assert.Equal(Meaning.Of(claim), Meaning.Of(Assert.Single(ScenarioParser.Parse("Feature: f\n" + scenario, TestContext.Current.CancellationToken).Claims)));
    }

    [Fact]
    public void A_feature_prints_shared_definitions_as_a_Background()
    {
        const string Block = "(big = Limit() == 100)\n(small = Limit() < 10)\n" +
            "2 ── Map(f) ──▶ 3    given big\n4 ── Map(f) ──▶ 5    given small    given big\n6 ── Map(f) ──▶ 7";
        var claims = ClaimParser.ParseBlock(Block, new Position(1, 1), TestContext.Current.CancellationToken).Claims;

        Assert.True(ClaimPrinter.TryPrintFeature("Limits", claims, out var feature));

        Assert.Equal(
            "Feature: Limits\n\n  Background:\n    Given (big = Limit() == 100)\n    And (small = Limit() < 10)\n" +
            "\n  Scenario: Map(f)\n    Given big\n    When 2 -- Map(f)\n    Then 3\n" +
            "\n  Scenario: Map(f)\n    Given small\n    And big\n    When 4 -- Map(f)\n    Then 5\n" +
            "\n  Scenario: Map(f)\n    When 6 -- Map(f)\n    Then 7\n",
            feature);
        Assert.Equal(claims.Select(Meaning.Of), ScenarioParser.Parse(feature, TestContext.Current.CancellationToken).Claims.Select(Meaning.Of));
    }

    /// <summary>In a Background, the definition would become what the other claim's plain <c>ready</c> means.</summary>
    [Fact]
    public void A_definition_whose_name_another_claim_uses_plainly_stays_inline()
    {
        Claim[] claims = [Assert.IsType<Claim>(Parsed("f() ──▶ 1    given (ready = Check())")), Assert.IsType<Claim>(Parsed("g() ──▶ 2    given ready"))];

        Assert.True(ClaimPrinter.TryPrintFeature("Clash", claims, out var feature));

        Assert.DoesNotContain("Background", feature, StringComparison.Ordinal);
        Assert.Equal(claims.Select(Meaning.Of), ScenarioParser.Parse(feature, TestContext.Current.CancellationToken).Claims.Select(Meaning.Of));
    }

    /// <summary>A Background has no Examples, so a definition that reads a column can't move there.</summary>
    [Fact]
    public void A_definition_that_reads_an_Examples_column_stays_in_its_outline()
    {
        const string Outline = "Feature: f\n  Scenario Outline: s\n    Given (ready = Check(<x>))\n    And (set = Limit() < 10)\n" +
            "    When Run(<x>)\n    Then 1\n\n    Examples:\n      | x |\n      | 1 |\n";
        var claims = ScenarioParser.Parse(Outline, TestContext.Current.CancellationToken).Claims;

        Assert.True(ClaimPrinter.TryPrintFeature("f", claims, out var feature));

        Assert.Contains("Background:\n    Given (set = Limit() < 10)\n\n", feature, StringComparison.Ordinal);
        Assert.Equal(Meaning.Of(Assert.Single(claims)), Meaning.Of(Assert.Single(ScenarioParser.Parse(feature, TestContext.Current.CancellationToken).Claims)));
    }

    [Fact]
    public void A_given_named_after_a_lambda_reads_back_in_either_layout()
    {
        var block = ClaimParser.ParseBlock("(inc = x => x + 1)\nf() ──▶ 1    given inc", new Position(1, 1), TestContext.Current.CancellationToken);
        var claim = Assert.Single(block.Claims);

        Assert.True(ClaimPrinter.TryPrintLine(claim, out var line));
        Assert.True(ClaimPrinter.TryPrintFeature("f", [claim], out var feature));

        Assert.Equal(Meaning.Of(claim), Meaning.Of(Assert.IsType<Claim>(Parsed(line))));
        Assert.Equal(Meaning.Of(claim), Meaning.Of(Assert.Single(ScenarioParser.Parse(feature, TestContext.Current.CancellationToken).Claims)));
    }

    [Fact]
    public void A_name_given_two_values_in_one_feature_stays_inline()
    {
        Claim[] claims =
        [
            Assert.IsType<Claim>(Parsed("f() ──▶ 1    given (big = a() == 1)")),
            Assert.IsType<Claim>(Parsed("g() ──▶ 2    given (big = b() == 2)")),
        ];

        Assert.True(ClaimPrinter.TryPrintFeature("Clash", claims, out var feature));

        Assert.DoesNotContain("Background", feature, StringComparison.Ordinal);
        Assert.Equal(claims.Select(Meaning.Of), ScenarioParser.Parse(feature, TestContext.Current.CancellationToken).Claims.Select(Meaning.Of));
    }

    [Fact]
    public void Printing_needs_its_arguments()
    {
        _ = Assert.Throws<ArgumentNullException>(() => ClaimPrinter.TryPrintLine(null!, out _));
        _ = Assert.Throws<ArgumentNullException>(() => ClaimPrinter.TryPrintScenario(null!, out _));
        _ = Assert.Throws<ArgumentNullException>(() => ClaimPrinter.TryPrintFeature(null!, [], out _));
        _ = Assert.Throws<ArgumentNullException>(() => ClaimPrinter.TryPrintFeature("f", null!, out _));
    }

    private static IClaimLine? Parsed(string line)
    {
        var result = ClaimParser.ParseLine(line, new Position(1, 1));
        Assert.True(result.Diagnostics.Count == 0, line + "\n" + string.Join("\n", result.Diagnostics));
        return result.Line;
    }
}

/// <summary>Generated claim lines, in the canonical spacing and order (givens, then checked notes, then prose) the printer gives back.</summary>
internal static class ClaimLines
{
    private static Gen<string> Pick(params string[] choices) => Gen.OneOf(choices.Select(Gen.Const).ToArray());

    private static readonly Gen<string> Atom = Gen.OneOf(
        Gen.Int[-9, 99].Select(static i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        Pick("a", "b", "xs", "card", "true", "null", "Ok", "None"),
        Pick("\"──▶\"", "\" --> \"", "\"a    b\"", "\"(x not called)\"", "\"given\"", "'|'", "\"\\\\\"", "1--2", "a--b"));

    private static readonly Gen<string> Expression = Gen.Recursive<string>((depth, inner) => depth > 2
        ? Atom
        : Gen.OneOf(
            Atom,
            Gen.Select(Pick("f", "Some", "Err", "size"), inner.Array[0, 2], static (f, args) => $"{f}({string.Join(", ", args)})"),
            Gen.Select(inner, Pick("g", "Map"), inner, static (r, f, a) => $"{r}.{f}({a})"),
            inner.Array[0, 3].Select(static items => $"[{string.Join(", ", items)}]"),
            Gen.Select(inner, Pick("==", "+", "<", "&&"), inner, static (l, op, r) => $"({l} {op} {r})"),
            inner.Select(static body => $"Map(x => {body})"),
            inner.Select(static body => $"Map(() => {body})"),
            Gen.Select(Pick("NewPet", "f"), inner, static (f, a) => $"{f}(name: {a})")));

    private static readonly Gen<string> Input = Gen.Frequency(
        (4, Expression),
        (1, Expression.Select(static e => "seed: " + e)));

    private static readonly Gen<string> Outcome = Gen.Frequency(
        (4, Expression),
        (1, Pick("throws ArgumentException", "throws Fail(1)")),
        (1, Expression.Select(static e => $"f({e}) runs")));

    private static readonly Gen<string> Given = Gen.OneOf(
        Expression.Select(static e => $"given g({e}) == 1"),
        Expression.Select(static e => $"given createPet({e}){To}Created"));

    private static readonly Gen<string> Check = Pick("(log not called)", "(_store.Save not called)");

    private static readonly Gen<string> Prose = Pick("every failure kept", "in order, then stop");

    // Where the arrows go, filled in with one spelling or the other; no expression holds these characters.
    private const char Call = '\u0001';
    private const char To = '\u0002';

    private static readonly Gen<string> Shapes = Gen.Select(
        Input.Array[0, 3],
        Pick("Op", "_orders.Place", "Parse"),
        Expression.Array[0, 2],
        Outcome,
        Given.Array[0, 2],
        Gen.Select(Check.Array[0, 2], Prose.Array[0, 2], static (checks, prose) => checks.Concat(prose)),
        static (inputs, op, args, outcome, given, notes) =>
            (inputs.Length == 0 ? "" : string.Join(", ", inputs) + Call) + $"{op}({string.Join(", ", args)}){To}{outcome}" +
            string.Concat(given.Concat(notes).Select(static part => "    " + part)));

    /// <summary>Lines in ASCII, the spelling the printer writes.</summary>
    public static readonly Gen<string> Lines = Shapes.Select(static shape => Spell(shape, " -- ", " --> "));

    /// <summary>Each line in both spellings: ASCII, then Unicode.</summary>
    public static readonly Gen<(string Ascii, string Unicode)> Spellings =
        Shapes.Select(static shape => (Spell(shape, " -- ", " --> "), Spell(shape, " ── ", " ──▶ ")));

    private static string Spell(string shape, string call, string to) =>
        shape.Replace(Call.ToString(), call, StringComparison.Ordinal).Replace(To.ToString(), to, StringComparison.Ordinal);
}
