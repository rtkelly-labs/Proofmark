using Xunit;
using static Proofmark.Generator.Tests.Parity.ResultfulRewrite;

namespace Proofmark.Generator.Tests.Parity;

/// <summary>Parity, rewrite half: each row of the agreed table, pinned by one line before and after.</summary>
public sealed class RewriteRules
{
    [Theory]
    [InlineData("Some 5 ── Map(f) ──▶ Some f(5)", "Some(5) ── Map(f) ──▶ Some(f(5))")]
    [InlineData("Some (Some \"SAVE10\") ── Flatten() ──▶ Some \"SAVE10\"", "Some(Some(\"SAVE10\")) ── Flatten() ──▶ Some(\"SAVE10\")")]
    [InlineData("(Some 5, Some 2) ── Plus() ──▶ Some 5.Plus(2)", "Some(5), Some(2) ── Plus() ──▶ Some(5.Plus(2))")]
    [InlineData("Fail [\"sold out\"] ── Map(f) ──▶ Fail [\"sold out\"]    (f not called)", "Fail([\"sold out\"]) ── Map(f) ──▶ Fail([\"sold out\"])    (f not called)")]
    [InlineData("None ── Map(f) ──▶ None", "None ── Map(f) ──▶ None")]
    [InlineData("Ok ── Bind(f) ──▶ f()", "Ok ── Bind(f) ──▶ f()")]
    [InlineData("seed 10, [5, 2, 3] ── FoldAsync(async (a, b) => a + b) ──▶ 20", "seed: 10, [5, 2, 3] ── FoldAsync((a, b) => a + b) ──▶ 20")]
    [InlineData("task of \"SAVE10\" ── Some() ──▶ Some \"SAVE10\"", "\"SAVE10\" ── Some() ──▶ Some(\"SAVE10\")")]
    [InlineData("Ok 1 ── SwitchAsync(f, g) ──▶ await f(1)    (g not called)", "Ok(1) ── SwitchAsync(f, g) ──▶ f(1)    (g not called)")]
    [InlineData("Ok 1 ── Switch(f, g) ──▶ f(1) runs", "Ok(1) ── Switch(f, g) ──▶ f(1) runs")]
    [InlineData("Ok \"SAVE10\" ── Map(code => code.Length) ──▶ Ok 6", "Ok(\"SAVE10\") ── Map(code => size(code)) ──▶ Ok(6)")]
    [InlineData("new Money(5) ── Plus(new Money(2)) ──▶ new Money(7)", "Money(5) ── Plus(Money(2)) ──▶ Money(7)")]
    [InlineData("Ok Unit.Value ── Map(f) ──▶ Ok f(Unit.Value)", "Ok(Unit) ── Map(f) ──▶ Ok(f(Unit))")]
    [InlineData("Ok 1 ── Cast() ──▶ Ok (TCast)1    (throws if the value isn't a TCast)", "Ok(1) ── Cast() ──▶ Ok(TCast(1))    (throws if the value isn't a TCast)")]
    [InlineData("Fail(null!) ──▶ throws ArgumentNullException", "Fail(null) ──▶ throws ArgumentNullException")]
    [InlineData("Fail(\"a\", \"b\") ──▶ Fail [\"a\", \"b\"]", "Fail(\"a\", \"b\") ──▶ Fail([\"a\", \"b\"])")]
    [InlineData("[5, 2] ── Reduce((a, b) => (a + b) * 2) ──▶ 14", "[5, 2] ── Reduce((a, b) => (a + b) * 2) ──▶ 14")]
    [InlineData("[5] ── Map(x => x - (1 - 2)) ──▶ [6]", "[5] ── Map(x => x - (1 - 2)) ──▶ [6]")]
    [InlineData("Ok 1 ── Bind(x => x > 0 ? Ok x : Fail \"neg\") ──▶ Ok 1", "Ok(1) ── Bind(x => x > 0 ? Ok(x) : Fail(\"neg\")) ──▶ Ok(1)")]
    [InlineData("[] ── Reduce(f) ──▶ throws ArgumentException", "[] ── Reduce(f) ──▶ throws ArgumentException")]
    [InlineData("Ok 1 ── Bind(decline) ──▶ throws f(1)", "Ok(1) ── Bind(decline) ──▶ throws f(1)")]
    [InlineData("(plusFunc runs only when both have a value)", "(plusFunc runs only when both have a value)")]
    public void A_line_is_rewritten(string before, string after) =>
        Assert.Equal(after, Line(before, [], isConversion: false).Text);

    [Theory]
    [InlineData("new None() ──▶ None", "None ──▶ None")]
    [InlineData("new[] { \"a\", \"b\" } ──▶ Fail [\"a\", \"b\"]", "[\"a\", \"b\"] ──▶ Fail([\"a\", \"b\"])")]
    [InlineData("new List { \"a\" } ──▶ Fail [\"a\"]", "[\"a\"] ──▶ Fail([\"a\"])")]
    public void A_conversion_line_has_an_input_and_no_call(string before, string after) =>
        Assert.Equal(after, Line(before, [], isConversion: true).Text);

    [Fact]
    public void A_definition_name_with_spaces_becomes_an_identifier_everywhere_in_its_block()
    {
        string[] block = ["(cap at 9 = async (a, b) => a + b <= 9 ? Some (a + b) : None)", "[5, 2, 3] ── ReduceUntil(cap at 9) ──▶ 7"];
        var names = NamesWithSpaces(block);

        Assert.Equal(
            ["(capAt9 = (a, b) => a + b <= 9 ? Some(a + b) : None)", "[5, 2, 3] ── ReduceUntil(capAt9) ──▶ 7"],
            block.Select(l => Line(l, names, isConversion: false).Text));
        Assert.Contains(Rules.NameWithSpaces, Line(block[1], names, isConversion: false).Rules);
    }

    [Theory]
    [InlineData("Ok 1 ── SwitchAsync(f, g) ──▶ await f(1)    (g not called)", "Ok(1) ── SwitchAsync(f, g) ──▶ f(1) runs    (g not called)")]
    [InlineData("Ok 1 ── TeeAsync(log) ──▶ Ok 1", "Ok(1) ── TeeAsync(log) ──▶ Ok(1)")]
    public void On_a_member_that_returns_nothing_an_awaited_call_runs(string before, string after) =>
        Assert.Equal(after, Line(before, [], isConversion: false, returnsNothing: true).Text);

    [Theory]
    [InlineData("Some 1 ── TeeAsync(log) ──▶ Some 1    (await log(1))", NoVerdict.CheckedLookingNote)]
    [InlineData("(Ok 1, Ok 2) ── Plus() ──▶ Ok (1, 2)", NoVerdict.TupleValue)]
    [InlineData("Ok (task) ── UnwrapAsync() ──▶ Ok    (task awaited)", NoVerdict.CompletedTask)]
    [InlineData("Some 1 ── Tee(log) ──▶ Some 1    (log(1) runs)", NoVerdict.CheckedLookingNote)]
    [InlineData("Option<string>.None ──▶ None", NoVerdict.TypeArguments)]
    [InlineData("a ── b ──▶ c ──▶ d", NoVerdict.Unparsed)]
    [InlineData("Ok 1 ── Map(=) ──▶ Ok 1", NoVerdict.Unparsed)]
    public void A_shape_without_a_verdict_is_named(string line, string reason) =>
        Assert.Contains(reason, Line(line, [], isConversion: false).NoVerdicts);
}
