using Proofmark.Expressions;
using Proofmark.Scenarios;
using Proofmark.Scenarios.Gherkin;
using Proofmark.Scenarios.Tests.Model;
using Xunit;

namespace Proofmark.Regression.Tests.Surface;

/// <summary>
/// Claims built from their records, as a host that writes claims (rather than parsing them) would: each prints in both
/// layouts and parses back to the same meaning. The suites only ever get these records from the parsers, so the public
/// API gate found their constructors unbound.
/// </summary>
public sealed class ClaimSurface
{
    [Fact]
    public void A_claim_built_by_hand_prints_as_a_line_and_a_scenario_and_parses_back_to_itself()
    {
        var notCalled = new NotCalledNote(T("f not called"), T("f"));
        var prose = new ProseNote(T("in order"));
        var prior = new GivenPriorCall(T("h(1) ──▶ Ok"), T("h(1)"), T("Ok"));
        var outcome = new ThenValue(T("6"));
        var claim = new Claim(
            Origin(),
            [new GivenCondition(T("g() == 1"), null), prior],
            new ClaimWhen([new ClaimInput(T("seed"), T("1")), new ClaimInput(null, T("xs"))], T("Fold(f)")),
            [outcome],
            [notCalled, prose],
            []);

        Assert.True(ClaimPrinter.TryPrintLine(claim, out var line));
        Assert.True(ClaimPrinter.TryPrintScenario(claim, out var scenario));

        Assert.Equal("seed: 1, xs -- Fold(f) --> 6    given g() == 1    given h(1) --> Ok    (f not called)    in order", line);
        Assert.Equal(
            "  Scenario: Fold(f)\n    in order\n    Given g() == 1\n    And h(1) --> Ok\n    When seed: 1, xs -- Fold(f)\n    Then 6\n    And f not called\n",
            scenario);
        Assert.Equal(Meaning.Of(claim), Meaning.Of(Assert.IsType<Claim>(ClaimParser.ParseLine(line, new Position(1, 1)).Line)));
        Assert.Equal(
            ("f not called", "in order", "h(1) ──▶ Ok", "6"),
            (notCalled.Text.Text, prose.Text.Text, prior.Text.Text, outcome.Text.Text));
    }

    [Fact]
    public void Outcomes_that_run_a_callback_or_throw_print_and_parse_back()
    {
        var runs = new ThenRuns(T("f(1) runs"), T("f(1)"));
        var throws = new ThenThrows(T("throws ArgumentException"), T("ArgumentException"));
        var ran = Claim([new ClaimInput(null, T("Some(1)"))], "Switch(f, g)", runs, [new NotCalledNote(T("g not called"), T("g"))]);
        var threw = Claim([new ClaimInput(null, T("[]"))], "Reduce(f)", throws, []);

        Assert.True(ClaimPrinter.TryPrintLine(ran, out var ranLine));
        Assert.True(ClaimPrinter.TryPrintLine(threw, out var threwLine));

        Assert.Equal(
            ("Some(1) -- Switch(f, g) --> f(1) runs    (g not called)", "[] -- Reduce(f) --> throws ArgumentException"),
            (ranLine, threwLine));
        Assert.Equal(Meaning.Of(ran), Meaning.Of(Assert.IsType<Claim>(ClaimParser.ParseLine(ranLine, new Position(1, 1)).Line)));
        Assert.Equal(Meaning.Of(threw), Meaning.Of(Assert.IsType<Claim>(ClaimParser.ParseLine(threwLine, new Position(1, 1)).Line)));
        Assert.Equal(("f(1) runs", "throws ArgumentException"), (runs.Text.Text, throws.Text.Text));
    }

    [Fact]
    public void A_definition_built_by_hand_resolves_a_given_that_names_it()
    {
        var definition = new ClaimDefinition(T("declined"), T("f() == 1"));
        var claim = new Claim(Origin(), [new GivenCondition(T("declined"), null)], new ClaimWhen([], T("Pay()")), [new ThenValue(T("Fail"))], [], []);

        var given = Assert.IsType<GivenCondition>(Assert.Single(ClaimParser.Resolve(claim, [definition]).Given));

        Assert.Equal(("declined", "f() == 1"), (given.Name, given.Text.Expression?.ToString()));
    }

    [Fact]
    public void An_origin_keeps_where_the_claim_came_from()
    {
        var tag = new Tag(new Position(1, 1), "@smoke");
        var origin = new ClaimOrigin(new Position(4, 3), "Pets", "Adoption", "adopt", [tag], [], []);

        Assert.Equal((new Position(4, 3), "@smoke"), (origin.Location, Assert.Single(origin.FeatureTags).Name));
    }

    private static Claim Claim(IReadOnlyList<ClaimInput> inputs, string operation, IClaimOutcome outcome, IReadOnlyList<IClaimNote> notes) =>
        new(Origin(), [], new ClaimWhen(inputs, T(operation)), [outcome], notes, []);

    private static ClaimOrigin Origin() => new(new Position(1, 1), null, null, null, [], [], []);

    /// <summary>A piece of claim text, with its expression when it parses as one.</summary>
    private static ClaimText T(string text) =>
        new(text, new Span(0, text.Length), new Position(1, 1), SpecParser.Parse(new Source(text)).Expression);
}
