using System.Text;
using Proofmark.Expressions;
using Proofmark.Scenarios.Common;

namespace Proofmark.Scenarios;

/// <summary>
/// Prints a claim in either layout: one line, or a Gherkin scenario. Each piece is printed as its author wrote it,
/// so reading the print gives the same claim. A claim one layout can't hold without changing its meaning is not
/// printed, and the method says so by returning <see langword="false"/>.
/// </summary>
public static class ClaimPrinter
{
    private static readonly HashSet<string> NoNames = new(StringComparer.Ordinal);

    private const string Gap = "    ";

    private static readonly string[] GherkinStarts =
    [
        "Given ", "When ", "Then ", "And ", "But ", "* ", "Feature:", "Business Need:", "Ability:", "Rule:",
        "Background:", "Example:", "Scenario:", "Scenario Outline:", "Scenario Template:", "Examples:", "Scenarios:",
        "@", "#", "|", "\"\"\"", "```",
    ];

    /// <summary>Prints a claim as one line.</summary>
    /// <param name="claim">The claim.</param>
    /// <param name="line">The line, or empty when the claim doesn't fit on one.</param>
    /// <returns>
    /// <c>when cart -- Place(cart), then Err(402), given f() == 1 ──▶ "cart -- Place(cart) --&gt; Err(402)    given f() == 1"</c>;
    /// <see langword="false"/> for two outcomes, examples, a piece with four spaces in a row, a prose note that
    /// would read back as a given or a check, or pieces that would join when read back.
    /// </returns>
    public static bool TryPrintLine(Claim claim, out string line)
    {
        ArgumentNullException.ThrowIfNull(claim);
        line = string.Empty;
        if (claim.Then.Count != 1 || claim.Examples.Count > 0 || !claim.Notes.All(LineSafe) ||
            Pieces(claim).Any(HasGap))
        {
            return false;
        }

        var text = new StringBuilder(When(claim.When)).Append(' ').Append(ClaimArrows.Outcome).Append(' ').Append(claim.Then[0].Text.Text);
        foreach (var given in claim.Given)
        {
            _ = text.Append(Gap).Append("given ").Append(Given(given, NoNames));
        }

        foreach (var note in claim.Notes)
        {
            _ = text.Append(Gap).Append(note is NotCalledNote notCalled ? $"({notCalled.Callee.Text} not called)" : note.Text.Text);
        }

        // A piece can still join the next one when read back: a bracket left open, or a quote that pairs with one in
        // a later note. The line is kept only if it reads back as the same pieces.
        var printed = text.ToString();
        if (!Written(claim).SequenceEqual(ClaimParser.ParseLine(printed, new Position(1, 1)).Line is Claim back ? Written(back) : [], StringComparer.Ordinal))
        {
            return false;
        }

        line = printed;
        return true;
    }

    /// <summary>Prints a claim as a Gherkin scenario, indented two spaces, with its prose notes as its description.</summary>
    /// <param name="claim">The claim.</param>
    /// <param name="scenario">The scenario, or empty when a prose note or a step would not read back as itself.</param>
    /// <returns>
    /// <see langword="false"/> when a prose note starts like a Gherkin line (<c>Given …</c>, <c>#</c>, <c>|</c>, …), or
    /// a note or a step starts or ends with white space a Gherkin reader trims (a non-breaking space, as at the end of
    /// a <c>//</c> comment).
    /// </returns>
    public static bool TryPrintScenario(Claim claim, out string scenario)
    {
        ArgumentNullException.ThrowIfNull(claim);
        return TryPrintScenario(claim, NoNames, out scenario);
    }

    /// <summary>Prints claims as one Gherkin feature.</summary>
    /// <param name="title">The feature's title.</param>
    /// <param name="claims">The claims, one scenario each.</param>
    /// <param name="feature">The feature, or empty when a claim can't be printed as a scenario.</param>
    /// <returns>
    /// <see langword="false"/> when <see cref="TryPrintScenario(Claim, out string)"/> refuses one of the claims. A named
    /// Given with one value in every claim is printed once, in a Background, and named in each scenario that uses it,
    /// unless a scenario would then read differently.
    /// </returns>
    public static bool TryPrintFeature(string title, IEnumerable<Claim> claims, out string feature)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(claims);
        feature = string.Empty;
        var all = claims.ToList();
        var definitions = Definitions(all);
        var text = new StringBuilder("Feature: ").Append(title).Append('\n');
        if (definitions.Count > 0)
        {
            _ = text.Append("\n  Background:\n");
            var keyword = string.Empty;
            foreach (var definition in definitions)
            {
                Step(text, ref keyword, "Given ", Given(definition, NoNames));
            }
        }

        var names = new HashSet<string>(definitions.Select(static d => d.Name!), StringComparer.Ordinal);
        foreach (var claim in all)
        {
            if (!TryPrintScenario(claim, names, out var scenario))
            {
                return false;
            }

            _ = text.Append('\n').Append(scenario);
        }

        feature = text.ToString();
        return true;
    }

    private static bool TryPrintScenario(Claim claim, HashSet<string> defined, out string scenario)
    {
        scenario = string.Empty;
        var steps = claim.Given.Select(given => given.Text.Text)
            .Concat([When(claim.When)])
            .Concat(claim.Then.Select(outcome => outcome.Text.Text))
            .Concat(claim.Notes.OfType<NotCalledNote>().Select(note => note.Callee.Text));
        if (!claim.Notes.OfType<ProseNote>().All(note => DescriptionSafe(note.Text.Text)) || !steps.All(Untrimmed))
        {
            return false;
        }

        var outline = claim.Examples.Count > 0;
        var name = claim.Origin.Scenario ?? claim.When.Operation.Text;
        var text = new StringBuilder();
        _ = text.Append("  ").Append(outline ? "Scenario Outline: " : "Scenario: ").Append(name).Append('\n');
        foreach (var note in claim.Notes.OfType<ProseNote>())
        {
            _ = text.Append("    ").Append(note.Text.Text).Append('\n');
        }

        var keyword = string.Empty;
        foreach (var given in claim.Given)
        {
            Step(text, ref keyword, "Given ", Given(given, defined));
        }

        Step(text, ref keyword, "When ", When(claim.When));
        foreach (var outcome in claim.Then)
        {
            Step(text, ref keyword, "Then ", outcome.Text.Text);
        }

        foreach (var note in claim.Notes.OfType<NotCalledNote>())
        {
            Step(text, ref keyword, "Then ", $"{note.Callee.Text} not called");
        }

        foreach (var examples in claim.Examples)
        {
            _ = text.Append("\n    Examples:").Append(examples.Name.Length == 0 ? "" : " " + examples.Name).Append('\n');
            Row(text, examples.Columns);
            foreach (var row in examples.Rows)
            {
                Row(text, row.Select(cell => cell.Text).ToList());
            }
        }

        scenario = text.ToString();
        return true;
    }

    /// <summary>
    /// A Given as text: a named one is <c>(big = Limit() == 100)</c>, or just <c>big</c> when
    /// <paramref name="defined"/> holds its name.
    /// </summary>
    private static string Given(IClaimGiven given, HashSet<string> defined) =>
        given is GivenCondition { Name: { } name }
            ? defined.Contains(name) ? name : $"({name} = {given.Text.Text})"
            : Written(given);

    /// <summary>A Given as printed: a prior call with the ASCII arrow, whichever its author typed.</summary>
    private static string Written(IClaimGiven given) =>
        given is GivenPriorCall prior ? $"{prior.Call.Text} {ClaimArrows.Outcome} {prior.Expected.Text}" : given.Text.Text;

    /// <summary>
    /// The named Givens a Background can hold for every one of <paramref name="claims"/>, in the order first met: those
    /// with one value, whose name no claim uses for something else, and that read no Examples column, which a Background
    /// has none of.
    /// </summary>
    private static List<GivenCondition> Definitions(List<Claim> claims)
    {
        var conditions = claims.SelectMany(static claim => claim.Given.OfType<GivenCondition>()).ToList();
        var bare = new HashSet<string>(conditions.Where(static given => given.Name is null).Select(static given => given.Text.Text), StringComparer.Ordinal);
        var perRow = new HashSet<string>(claims.SelectMany(PerRow), StringComparer.Ordinal);
        return [.. conditions
            .Where(given => given.Name is { } name && !bare.Contains(name) && !perRow.Contains(name))
            .GroupBy(static given => given.Name!, StringComparer.Ordinal)
            .Where(static group => group.Select(static given => given.Text.Text).Distinct(StringComparer.Ordinal).Count() == 1)
            .Select(static group => group.First())];
    }

    /// <summary>The names of the claim's Givens that read an Examples column: <c>(ready = Check(&lt;x&gt;))</c> ──▶ <c>ready</c>.</summary>
    private static IEnumerable<string> PerRow(Claim claim)
    {
        var columns = claim.Examples.SelectMany(static examples => examples.Columns).Select(static column => $"<{column}>").ToList();
        return claim.Given.OfType<GivenCondition>()
            .Where(given => given.Name is not null && columns.Exists(column => Strings.Contains(given.Text.Text, column)))
            .Select(static given => given.Name!);
    }

    private static string When(ClaimWhen when) =>
        when.Inputs.Count == 0
            ? when.Operation.Text
            : $"{string.Concat(when.Inputs.Select(Input))} {ClaimArrows.Call} {when.Operation.Text}";

    /// <summary>
    /// An input after its comma or label. A value that starts with an ASCII call arrow (<c>seed:-- x</c>, which is
    /// <c>-(-x)</c>) keeps the comma or colon against it: a space there would make the dashes a second call arrow.
    /// </summary>
    private static string Input(ClaimInput input, int index)
    {
        var value = input.Value.Text;
        var opensWithArrow = value.StartsWith(ClaimArrows.Call, StringComparison.Ordinal) &&
            ClaimLineReader.IsEdge(value.PadRight(ClaimArrows.Call.Length + 1)[ClaimArrows.Call.Length]);
        var gap = opensWithArrow ? string.Empty : " ";
        var named = input.Name is null ? string.Empty : $"{input.Name.Text}:";
        return index == 0
            ? input.Name is null ? value : $"{named}{gap}{value}"
            : input.Name is null ? $",{gap}{value}" : $", {named}{gap}{value}";
    }

    private static void Step(StringBuilder text, ref string keyword, string kind, string step)
    {
        _ = text.Append("    ").Append(keyword == kind ? "And " : kind).Append(step).Append('\n');
        keyword = kind;
    }

    private static void Row(StringBuilder text, IReadOnlyList<string> cells)
    {
        _ = text.Append("      |");
        foreach (var cell in cells)
        {
            _ = text.Append(' ').Append(Strings.Replace(Strings.Replace(Strings.Replace(cell, "\\", "\\\\"), "|", "\\|"), "\n", "\\n")).Append(" |");
        }

        _ = text.Append('\n');
    }

    /// <summary>Whether prose reads back as itself as a description line, which Gherkin trims and reads for keywords.</summary>
    private static bool DescriptionSafe(string prose) =>
        Untrimmed(prose) && !GherkinStarts.Any(start => prose.StartsWith(start, StringComparison.Ordinal));

    /// <summary>Whether Gherkin, which trims every line, would leave the text as it is.</summary>
    private static bool Untrimmed(string text) => text.Trim().Length == text.Length;

    /// <summary>Whether a note reads back as itself after a four-space gap.</summary>
    private static bool LineSafe(IClaimNote note)
    {
        if (note is NotCalledNote)
        {
            return true;
        }

        var text = note.Text.Text;
        var parenthesised = text[0] == '(' && text[text.Length - 1] == ')';
        var given = text.StartsWith("given", StringComparison.Ordinal) &&
            (text.Length == 5 || !(char.IsLetterOrDigit(text[5]) || text[5] == '_'));
        return !given &&
            !(parenthesised && (text.EndsWith(" not called)", StringComparison.Ordinal) ||
                text.EndsWith(" runs)", StringComparison.Ordinal) ||
                text.StartsWith("(await ", StringComparison.Ordinal)));
    }

    /// <summary>Whether four or more spaces separate two top-level tokens, where a claim line would split.</summary>
    private static bool HasGap(string piece)
    {
        var tokens = ClaimLineReader.Split(piece);
        var depth = 0;
        for (var i = 1; i < tokens.Count - 1; i++)
        {
            depth = ClaimLineReader.Nest(depth, tokens[i - 1].Kind);
            if (depth == 0 && tokens[i].Span.Start - tokens[i - 1].Span.End >= Gap.Length)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Each piece as a line writes it: a <c>not called</c> note in its parentheses.</summary>
    private static IEnumerable<string> Written(Claim claim) =>
        Pieces(claim).Take(claim.When.Inputs.Count + 2 + claim.Given.Count)
            .Concat(claim.Notes.Select(note => note is NotCalledNote notCalled ? $"({notCalled.Callee.Text} not called)" : note.Text.Text));

    private static IEnumerable<string> Pieces(Claim claim) =>
        claim.When.Inputs.Select(input => input.Value.Text)
            .Concat([claim.When.Operation.Text, claim.Then[0].Text.Text])
            .Concat(claim.Given.Select(Written))
            .Concat(claim.Notes.Select(note => note.Text.Text));
}
