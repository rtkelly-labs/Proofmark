namespace Proofmark.Scenarios;

/// <summary>
/// The claim arrows' spellings, in one place while the notation is provisional. ASCII is canonical: the printer,
/// diagnostics and docs write <c>--</c> before the call and <c>--&gt;</c> before the outcome, and a ligature font can
/// draw them as arrows. The Unicode <c>──</c> and <c>──▶</c> are read as well. Because <c>1--2</c> is CEL
/// (<c>1 - -2</c>), an ASCII arrow counts only with white space, the line's edge or a Unicode arrow on both sides.
/// <code>
/// x -- f(x) --> 1--2    the call f(x) on x, expected 1 - -2
/// x ── f(x) ──▶ 1--2    the same claim
/// </code>
/// </summary>
internal static class ClaimArrows
{
    /// <summary>The arrow before the call under test.</summary>
    public const string Call = "--";

    /// <summary>The arrow before the outcome.</summary>
    public const string Outcome = "-->";

    /// <summary>The Unicode arrow before the call, two U+2500, read but never written.</summary>
    public const string UnicodeCall = "──";

    /// <summary>The Unicode arrow before the outcome, two U+2500 and a U+25B6, read but never written.</summary>
    public const string UnicodeOutcome = "──▶";

    /// <summary>The outcome arrow as a doc comment may spell it, its <c>&gt;</c> an XML entity.</summary>
    public const string EscapedOutcome = "--&gt;";
}
