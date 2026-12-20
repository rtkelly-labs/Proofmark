namespace Proofmark.Scenarios.Tests.Model;

/// <summary>
/// A claim's meaning as one line of text, without locations: two claims with equal shapes say the same thing, wherever
/// each piece of their text sits. Expressions print in slice 1's canonical form, and a text that did not parse shows
/// as <c>?text</c>.
/// </summary>
internal static class Meaning
{
    public static string Of(Claim claim) => string.Join(
        "  ",
        new[]
        {
            claim.Given.Count == 0 ? null : "given " + string.Join(" & ", claim.Given.Select(Given)),
            "when " + (claim.When.Inputs.Count == 0 ? "" : string.Join(", ", claim.When.Inputs.Select(Input)) + " ── ") +
            Text(claim.When.Operation),
            "then " + string.Join(" & ", claim.Then.Select(Outcome)),
            claim.Notes.Count == 0 ? null : "notes " + string.Join(" & ", claim.Notes.Select(Note)),
        }.Where(part => part is not null));

    private static string Input(ClaimInput input) =>
        (input.Name is null ? "" : input.Name.Text + ": ") + Text(input.Value);

    private static string Given(IClaimGiven given) => given switch
    {
        GivenPriorCall prior => $"{Text(prior.Call)} ──▶ {Text(prior.Expected)}",
        GivenCondition { Name: { } name } named => $"{name}={Text(named.Text)}",
        _ => Text(given.Text),
    };

    private static string Outcome(IClaimOutcome outcome) => outcome switch
    {
        ThenThrows throws => "throws " + Text(throws.Exception),
        ThenRuns runs => Text(runs.Call) + " runs",
        _ => Text(outcome.Text),
    };

    private static string Note(IClaimNote note) => note switch
    {
        NotCalledNote notCalled => Text(notCalled.Callee) + " not called",
        _ => "'" + note.Text.Text + "'",
    };

    private static string Text(ClaimText text) => text.Expression?.ToString() ?? "?" + text.Text;
}
