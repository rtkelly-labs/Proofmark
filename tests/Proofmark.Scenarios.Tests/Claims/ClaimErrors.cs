using Proofmark.Expressions;
using Proofmark.Scenarios.Tests.Model;
using Xunit;

namespace Proofmark.Scenarios.Tests.Claims;

/// <summary>Claim lines Proofmark refuses, each with its whole message and the place it points at.</summary>
public sealed class ClaimErrors
{
    [Theory]
    [InlineData(
        "a ── f(a) ── g() ──▶ 1",
        "PM0620",
        "3:15",
        "PM0620 a claim has one call under test, but this one has 2 '──'; chain the calls in one operation, or move setup into a given")]
    [InlineData(
        "a ── ──▶ 1",
        "PM0621",
        "3:10",
        "PM0621 the claim has no operation; write inputs ── operation ──▶ expected")]
    [InlineData(
        "f() ──▶    ",
        "PM0622",
        "3:9",
        "PM0622 the claim has nothing after '──▶'; write the expected outcome")]
    [InlineData(
        "f() ──▶ 1    given",
        "PM0623",
        "3:18",
        "PM0623 'given' needs a condition, e.g. given _payments.Charge(card, amount) == Err(Declined)")]
    [InlineData(
        "f() ──▶ 1    given g() ──▶",
        "PM0625",
        "3:28",
        "PM0625 a prior call needs a call and its outcome, e.g. given createPet(pet) ──▶ Created")]
    [InlineData(
        "f() ──▶ 1    given ──▶ Created",
        "PM0625",
        "3:24",
        "PM0625 a prior call needs a call and its outcome, e.g. given createPet(pet) ──▶ Created")]
    [InlineData(
        "f() ──▶ None    (log(1) runs)",
        "PM0510",
        "3:21",
        "PM0510 notes are prose or (x not called); move 'log(1) runs' to the outcome")]
    [InlineData(
        "f() ──▶ 1    (await log(\"x\"))",
        "PM0511",
        "3:19",
        "PM0511 Proofmark has no async: tasks are awaited for you; write log(\"x\")")]
    [InlineData(
        "await f(1) ──▶ 1",
        "PM0511",
        "3:5",
        "PM0511 Proofmark has no async: tasks are awaited for you; write f(1)")]
    [InlineData(
        "xs ── Map(async x => x) ──▶ 1",
        "PM0511",
        "3:15",
        "PM0511 Proofmark has no async: tasks are awaited for you; write Map(x => x)")]
    [InlineData(
        "f() ──▶ 1    given the card is declined",
        "PM0602",
        "3:24",
        "PM0602 'the card is declined' is not an expression; Proofmark steps are expressions, e.g. _payments.Charge(card, amount) == Err(Declined)")]
    [InlineData(
        "a, , b ── f() ──▶ 1",
        "PM0624",
        "3:8",
        "PM0624 an input is missing before this comma; write inputs as a, b ── operation")]
    [InlineData(
        "f() ──▶ 1 +",
        "PM0103",
        "3:16",
        "PM0103 expected a value after '+', but the expression ended")]
    public void A_refused_claim_says_why_and_where(string line, string code, string at, string message)
    {
        var result = ClaimParser.ParseLine(line, new Position(3, 5));

        var error = result.Diagnostics[0];
        Assert.Equal((code, at, message), (error.Code, error.Position.ToString(), error.ToString()));
    }

    [Theory]
    [InlineData("a ── f(a) ── g() ──▶ 1")]
    [InlineData("a ── ──▶ 1")]
    [InlineData("f() ──▶    ")]
    public void A_claim_with_a_broken_frame_gives_no_claim(string line) =>
        Assert.Null(ClaimParser.ParseLine(line, new Position(1, 1)).Line);

    [Fact]
    public void A_name_defined_twice_in_a_block_is_refused_and_the_first_definition_stands()
    {
        var result = ClaimParser.ParseBlock("(d = f() == 1)\na ── g(a) ──▶ 1    given d\n  (d = f() == 2)", new Position(10, 5), TestContext.Current.CancellationToken);

        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(
            ("12:4", "PM0628 'd' is already defined at 10:6; give each definition its own name"),
            (error.Position.ToString(), error.ToString()));
        Assert.Equal("given d=f() == 1  when a ── g(a)  then 1", Meaning.Of(Assert.Single(result.Claims)));
        Assert.Equal(
            ("10:6", "'d' is already defined at doc.cs:20:6; give each definition its own name"),
            (error.Related.ToString(), error.MessageWith(p => $"doc.cs:{p.Line + 10}:{p.Column}")));
    }

    [Fact]
    public void A_refused_note_or_given_leaves_the_rest_of_the_claim()
    {
        var claim = Assert.IsType<Claim>(ClaimParser.ParseLine("f() ──▶ 1    given    (log(1) runs)    ok", new Position(1, 1)).Line);

        Assert.Equal((0, 1), (claim.Given.Count, claim.Notes.Count));
    }
}
