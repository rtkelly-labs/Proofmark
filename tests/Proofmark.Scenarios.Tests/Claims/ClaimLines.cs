using Proofmark.Expressions;
using Proofmark.Scenarios.Tests.Model;
using Xunit;

namespace Proofmark.Scenarios.Tests.Claims;

/// <summary>
/// A claim line splits on the top-level <c>──</c> and <c>──▶</c>; after the outcome, four or more spaces start a note
/// or a given, and <c>given</c> can repeat.
/// </summary>
public sealed class ClaimLines
{
    [Theory]
    [InlineData("Some(2) ── Map(x => x + 1) ──▶ Some(3)", "when Some(2) ── Map(x => x + 1)  then Some(3)")]
    [InlineData("Parse(\"1\") ──▶ Ok(1)", "when Parse(\"1\")  then Ok(1)")]
    [InlineData("── Parse(\"1\") ──▶ Ok(1)", "when Parse(\"1\")  then Ok(1)")]
    [InlineData("cart, card ── _orders.Place(cart, card) ──▶ Err(402)", "when cart, card ── _orders.Place(cart, card)  then Err(402)")]
    [InlineData("[a, b], {'k': c} ── f() ──▶ 1", "when [a, b], {\"k\": c} ── f()  then 1")]
    [InlineData("[]                  ── Reduce() ──▶ throws ArgumentException", "when [] ── Reduce()  then throws ArgumentException")]
    [InlineData("Some(1) ── Switch(f, g) ──▶ f(1) runs    (g not called)", "when Some(1) ── Switch(f, g)  then f(1) runs  notes g not called")]
    [InlineData("seed: 10, [5, 2, 3] ── Fold((a, b) => a + b) ──▶ 20", "when seed: 10, [5, 2, 3] ── Fold((a, b) => a + b)  then 20")]
    [InlineData("seed:, x ── f() ──▶ 1", "when ?seed:, x ── f()  then 1")]
    [InlineData("f(\"a ── b ──▶ c\") ──▶ 1", "when f(\"a ── b ──▶ c\")  then 1")]
    [InlineData("f(x ── y) ──▶ 1", "when ?f(x ── y)  then 1")]
    [InlineData("NewPet(name: \"Rex\") ──▶ Created", "when NewPet(name: \"Rex\")  then Created")]
    [InlineData("seed: 1, xs ── Fold(f, start: 0) ──▶ 1", "when seed: 1, xs ── Fold(f, start: 0)  then 1")]
    [InlineData("xs ── Map(() => Ok) ──▶ [Ok]", "when xs ── Map(() => Ok)  then [Ok]")]
    public void A_claim_splits_on_its_top_level_arrows(string line, string shape) => Assert.Equal(shape, ShapeOf(line));

    [Theory]
    [InlineData("Some(2) -- Map(x => x + 1) --> Some(3)", "when Some(2) ── Map(x => x + 1)  then Some(3)")]
    [InlineData("1--2 --> -1", "when 1 - -2  then -1")]
    [InlineData("x -- f(x) --> 1--2", "when x ── f(x)  then 1 - -2")]
    [InlineData("-- Parse(\"1\") --> Ok(1)", "when Parse(\"1\")  then Ok(1)")]
    [InlineData("a\t--\tf(a)\t-->\t1", "when a ── f(a)  then 1")]
    [InlineData("a --- f(a) --> 1", "when a - --f(a)  then 1")]
    [InlineData("a--f(a) --> 1", "when a - -f(a)  then 1")]
    [InlineData("a ── f(a) --> 1", "when a ── f(a)  then 1")]
    [InlineData("a -- f(a) ──▶ 1", "when a ── f(a)  then 1")]
    [InlineData("f(x -- y) --> 1", "when f(x - -y)  then 1")]
    [InlineData("f(\"a -- b --> c\") --> 1", "when f(\"a -- b --> c\")  then 1")]
    [InlineData("a -- f(a) --> Conflict    given create(a) --> Created", "given create(a) ──▶ Created  when a ── f(a)  then Conflict")]
    [InlineData("a -- f(a) --> 1    given g(a) == 1--2", "given g(a) == 1 - -2  when a ── f(a)  then 1")]
    public void An_ASCII_arrow_counts_only_with_white_space_on_both_sides(string line, string shape) =>
        Assert.Equal(shape, ShapeOf(line));

    [Theory]
    [InlineData("a.?b -- f(a.?b) --> [?x, 1]", "when a.?b ── f(a.?b)  then [?x, 1]")]
    [InlineData("{?k: v} ── Get(m[?k]) ──▶ optional.of(1)", "when {?k: v} ── Get(m[?k])  then optional.of(1)")]
    [InlineData("m[?k]--1 --> {?\"k\": v}", "when m[?k] - -1  then {?\"k\": v}")]
    [InlineData("[?a -- b] --> 1", "when [?a - -b]  then 1")]
    [InlineData("m[?a -- b] --> 1", "when m[?a - -b]  then 1")]
    [InlineData("{?k: a -- b} --> 1", "when {?k: a - -b}  then 1")]
    [InlineData("x -- f([?a --> b]) --> 1", "when x ── ?f([?a --> b])  then 1")]
    [InlineData("a.?b -- f(a) --> 1    given g(a.?b) --> [?y]", "given g(a.?b) ──▶ [?y]  when a.?b ── f(a)  then 1")]
    public void Optional_selections_elements_and_entries_leave_the_arrows_alone(string line, string shape) =>
        Assert.Equal(shape, ShapeOf(line));

    [Theory]
    [InlineData("a -- f(a) ---> 1")]
    [InlineData("a -- f(a)-->1")]
    [InlineData("a -- f(a) -->= 1")]
    [InlineData("a -- f(a) --▶ 1")]
    [InlineData("a -- f(a) -- > 1")]
    [InlineData("f(x --> y)")]
    public void ASCII_dashes_without_white_space_around_them_are_no_outcome(string line) =>
        Assert.IsType<ClaimProse>(ClaimParser.ParseLine(line, new Position(1, 1)).Line);

    [Theory]
    [InlineData("a ── f(a) ──▶ Ok(1)    given g(a) == 1", "given g(a) == 1  when a ── f(a)  then Ok(1)")]
    [InlineData("a ── f(a) ──▶ Ok(1)    given g(a) == 1    given h() == 2", "given g(a) == 1 & h() == 2  when a ── f(a)  then Ok(1)")]
    [InlineData("a ── f(a) ──▶ Conflict    given create(a) ──▶ Created", "given create(a) ──▶ Created  when a ── f(a)  then Conflict")]
    [InlineData("a ── f(a) ──▶ Ok(1)    every failure kept", "when a ── f(a)  then Ok(1)  notes 'every failure kept'")]
    [InlineData("a ── f(a) ──▶ Ok(1)    (no step called)", "when a ── f(a)  then Ok(1)  notes '(no step called)'")]
    [InlineData("a ── f(a) ──▶ Ok(1)    (bindFunc not called)    (g not called)", "when a ── f(a)  then Ok(1)  notes bindFunc not called & g not called")]
    [InlineData("a ── f(a) ──▶ Ok(1)    (\"log\" not called)", "when a ── f(a)  then Ok(1)  notes \"log\" not called")]
    [InlineData("a ── f(a) ──▶ Ok(1)    (second step not called)", "when a ── f(a)  then Ok(1)  notes '(second step not called)'")]
    [InlineData("a ── f(a) ──▶ Ok(1)    it's fine    (g not called)", "when a ── f(a)  then Ok(1)  notes 'it's fine' & g not called")]
    [InlineData("a ── f(a) ──▶ Ok(1)    it's \"fine    given g() == 1", "given g() == 1  when a ── f(a)  then Ok(1)  notes 'it's \"fine'")]
    [InlineData("a ── f(a) ──▶ Ok(1)    \u00A0    x", "when a ── f(a)  then Ok(1)  notes '\u00A0' & 'x'")]
    [InlineData("a ── f(a) ──▶ Ok(1)    x    (open", "when a ── f(a)  then Ok(1)  notes 'x' & '(open'")]
    [InlineData("a ── f(a) ──▶ Ok (1, 2)   x", "when a ── f(a)  then ?Ok (1, 2)   x")]
    [InlineData("a ── f(a) ──▶ g(1,    2)", "when a ── f(a)  then g(1, 2)")]
    [InlineData("a ── f(a) ──▶ 1    given (big = Limit() == 100)", "given big=Limit() == 100  when a ── f(a)  then 1")]
    [InlineData("a ── f(a) ──▶ 1    given ( big =  Limit() )", "given big=Limit()  when a ── f(a)  then 1")]
    [InlineData("a ── f(a) ──▶ 1    given (a) == (b)", "given a == b  when a ── f(a)  then 1")]
    [InlineData("a ── f(a) ──▶     Ok(1)", "when a ── f(a)  then Ok(1)")]
    [InlineData("a ── f(a) ──▶ Ok(1)    (", "when a ── f(a)  then Ok(1)  notes '('")]
    [InlineData("a ── f(a) ──▶ Ok(1)    go x runs)", "when a ── f(a)  then Ok(1)  notes 'go x runs)'")]
    [InlineData("a ── f(a) ──▶ Ok(1)    xawait y)", "when a ── f(a)  then Ok(1)  notes 'xawait y)'")]
    public void Four_spaces_after_the_outcome_start_a_given_or_a_note(string line, string shape) =>
        Assert.Equal(shape, ShapeOf(line));

    [Fact]
    public void Each_part_knows_where_it_is()
    {
        var claim = Claim("cart ── Place(cart) ──▶ Ok    given f() == 1    (g not called)", new Position(7, 9));

        Assert.Equal(
            ["7:9 cart 0-4", "7:17 Place(cart) 8-19", "7:33 Ok 24-26", "7:45 f() == 1 36-44"],
            new[] { claim.When.Inputs[0].Value, claim.When.Operation, claim.Then[0].Text, claim.Given[0].Text }
                .Select(text => $"{text.Position} {text.Text} {text.Span.Start}-{text.Span.End}"));
        Assert.Equal("7:9", claim.Location.ToString());
        Assert.Equal("2:5", Claim("  f() ──▶ 1", new Position(2, 3)).Location.ToString());
    }

    [Theory]
    [InlineData("(f = g)", "f", "g")]
    [InlineData("(f = g(1) + 1)", "f", "g(1) + 1")]
    [InlineData("  ( declined  =  pay() == Err(Declined) )", "declined", "pay() == Err(Declined)")]
    [InlineData("(f = x => x + 1)", "f", "x => x + 1")]
    [InlineData("(pair = (a, b) => [a, b])", "pair", "(a, b) => [a, b]")]
    [InlineData("(ok = () => Ok)", "ok", "() => Ok")]
    [InlineData("(pet = NewPet(name: \"Rex\"))", "pet", "NewPet(name: \"Rex\")")]
    public void A_definition_names_an_expression(string line, string name, string value)
    {
        var definition = Assert.IsType<ClaimDefinition>(ClaimParser.ParseLine(line, new Position(1, 1)).Line);

        Assert.Equal((name, value), (definition.Name.Text, definition.Value.Expression!.ToString()));
        Assert.Equal(definition.Name.Position, definition.Location);
    }

    [Theory]
    [InlineData("(plusFunc runs only when both have a value)")]
    [InlineData("(f == 1)")]
    [InlineData("(f = 1")]
    [InlineData("(f)")]
    [InlineData("every failure kept")]
    [InlineData("f(x ── y)")]
    [InlineData("(1 = 2)")]
    [InlineData("(f = )")]
    [InlineData("a ─ b")]
    [InlineData("a ─ ─▶ b")]
    public void A_line_without_an_outcome_arrow_is_prose(string line)
    {
        var prose = Assert.IsType<ClaimProse>(ClaimParser.ParseLine(line, new Position(1, 1)).Line);

        Assert.Equal((line.Trim(), prose.Text.Position), (prose.Text.Text, prose.Location));
    }

    [Theory]
    [InlineData("(a = 1) || (b = 2)")]
    [InlineData("(a = )")]
    [InlineData("(1 = 2)")]
    public void A_line_that_only_looks_like_a_definition_is_prose(string line) =>
        Assert.IsType<ClaimProse>(ClaimParser.ParseLine(line, new Position(1, 1)).Line);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_line_is_nothing(string line)
    {
        var result = ClaimParser.ParseLine(line, new Position(1, 1));

        Assert.Equal((null, 0), (result.Line, result.Diagnostics.Count));
    }

    [Fact]
    public void A_block_resolves_given_names_against_its_definitions()
    {
        const string Block = "(declined = pay() == Err(Declined))\n\nevery claim below is about paying\n" +
            "a ── f(a) ──▶ Err(402)    given declined\nb ── f(b) ──▶ Ok    given other";

        var result = ClaimParser.ParseBlock(Block, new Position(10, 5), TestContext.Current.CancellationToken);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(
            ["given declined=pay() == Err(Declined)  when a ── f(a)  then Err(402)", "given other  when b ── f(b)  then Ok"],
            result.Claims.Select(Meaning.Of));
        Assert.Equal(["10:6", "12:1", "13:1", "14:1"], result.Lines.Select(line => line.Location.ToString()));
        Assert.Equal(new Span(71, 72), result.Claims[0].When.Inputs[0].Value.Span);
    }

    [Fact]
    public void Resolving_needs_a_claim() =>
        Assert.Throws<ArgumentNullException>(() => ClaimParser.Resolve(null!, []));

    [Fact]
    public void Resolving_without_definitions_changes_nothing()
    {
        var claim = Claim("a ── f(a) ──▶ 1    given x", new Position(1, 1));

        Assert.Equal(claim, ClaimParser.Resolve(claim, null!));
    }

    [Fact]
    public void A_cancelled_block_read_stops() =>
        Assert.Throws<OperationCanceledException>(() => ClaimParser.ParseBlock("f() ──▶ 1", new Position(1, 1), new CancellationToken(canceled: true)));

    [Fact]
    public void Text_is_required()
    {
        _ = Assert.Throws<ArgumentNullException>(() => ClaimParser.ParseLine(null!, new Position(1, 1)));
        _ = Assert.Throws<ArgumentNullException>(() => ClaimParser.ParseBlock(null!, new Position(1, 1), TestContext.Current.CancellationToken));
    }

    private static string ShapeOf(string line) => Meaning.Of(Claim(line, new Position(1, 1)));

    private static Claim Claim(string line, Position start)
    {
        return Assert.IsType<Claim>(ClaimParser.ParseLine(line, start).Line);
    }
}
