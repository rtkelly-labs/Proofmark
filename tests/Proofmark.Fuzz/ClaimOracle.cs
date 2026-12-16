using Proofmark.Expressions;
using Proofmark.Scenarios;
using Proofmark.Scenarios.Tests.Model;

namespace Proofmark.Fuzz;

/// <summary>
/// The one-line claim parser: no exception, every diagnostic inside the text, and a claim that parsed cleanly prints to
/// a line, and to a feature, that parse back to the same meaning and print the same again.
/// </summary>
internal static class ClaimOracle
{
    private static readonly Position Start = new(3, 5);

    public static void Check(string text)
    {
        var block = ClaimParser.ParseBlock(text, Start);
        Positions.RequireInside(block.Diagnostics, text, Start, "claim block");

        var first = text.Split('\n')[0];
        var line = ClaimParser.ParseLine(first, Start);
        Positions.RequireInside(line.Diagnostics, first, Start, "claim line");
        if (line is { Line: Claim claim, Diagnostics.Count: 0 })
        {
            RoundTrip(claim, first);
        }
    }

    /// <summary>Line → print → line, and line → feature → claim, keep the meaning; printing again changes nothing.</summary>
    public static void RoundTrip(Claim claim, string input)
    {
        var meaning = Meaning.Of(claim);
        if (ClaimPrinter.TryPrintLine(claim, out var printed))
        {
            var again = ClaimParser.ParseLine(printed, new Position(1, 1));
            var detail = $"printed: {OracleException.Quote(printed)}\n{string.Join("\n", again.Diagnostics.Select(static d => d.Render()))}";
            OracleException.Require(again is { Line: Claim, Diagnostics.Count: 0 }, "a printed claim line parses cleanly", input, detail);
            var back = (Claim)again.Line!;
            OracleException.Require(string.Equals(Meaning.Of(back), meaning, StringComparison.Ordinal), "print then parse keeps the claim's meaning", input, $"{detail}\nbefore: {meaning}\nafter:  {Meaning.Of(back)}");
            OracleException.Require(ClaimPrinter.TryPrintLine(back, out var reprinted) && string.Equals(reprinted, printed, StringComparison.Ordinal), "printing a claim line is stable", input, detail);
        }

        if (ClaimPrinter.TryPrintFeature("Fuzz", [claim], out var feature))
        {
            // A scenario lists its checked notes, then its description's prose (ScenarioParser's documented order).
            meaning = Meaning.Of(claim with { Notes = [.. claim.Notes.OfType<NotCalledNote>(), .. claim.Notes.OfType<ProseNote>()] });
            var parsed = ScenarioParser.Parse(feature);
            var detail = $"feature:\n{feature}\n{string.Join("\n", parsed.Diagnostics.Select(static d => d.Render()))}";
            OracleException.Require(parsed is { Claims.Count: 1, Diagnostics.Count: 0 }, "a printed feature parses cleanly to one claim", input, detail);
            var back = parsed.Claims[0];
            OracleException.Require(string.Equals(Meaning.Of(back), meaning, StringComparison.Ordinal), "line to feature to claim keeps the meaning", input, $"{detail}\nbefore: {meaning}\nafter:  {Meaning.Of(back)}");
            OracleException.Require(ClaimPrinter.TryPrintFeature("Fuzz", [back], out var again) && string.Equals(again, feature, StringComparison.Ordinal), "printing a feature is stable", input, detail);
        }
    }
}
