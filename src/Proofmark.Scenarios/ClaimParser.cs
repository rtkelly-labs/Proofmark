using Proofmark.Expressions;

namespace Proofmark.Scenarios;

/// <summary>A line of a claim block: a <see cref="Claim"/>, a <see cref="ClaimDefinition"/> or <see cref="ClaimProse"/>.</summary>
public interface IClaimLine
{
    /// <summary>Where the line's content starts.</summary>
    Position Location { get; }
}

/// <summary>A named definition: <c>(declined = _payments.Charge(card, amount) == Err(Declined))</c>.</summary>
/// <remarks><c>given declined</c> in the same block stands for the definition's value.</remarks>
/// <param name="Name">The name.</param>
/// <param name="Value">What it stands for.</param>
public sealed record ClaimDefinition(ClaimText Name, ClaimText Value) : IClaimLine
{
    /// <summary>Where the name starts.</summary>
    public Position Location => Name.Position;
}

/// <summary>A line with no top-level <c>──▶</c> that is not a definition: prose for the reader.</summary>
/// <param name="Text">The line, trimmed.</param>
public sealed record ClaimProse(ClaimText Text) : IClaimLine
{
    /// <summary>Where the prose starts.</summary>
    public Position Location => Text.Position;
}

/// <summary>The outcome of <see cref="ClaimParser.ParseLine"/>.</summary>
/// <param name="Line">The line, or <see langword="null"/> for a blank line or a claim too malformed to read.</param>
/// <param name="Diagnostics">Every diagnostic, in source order.</param>
public sealed record ClaimLineResult(IClaimLine? Line, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>The outcome of <see cref="ClaimParser.ParseBlock"/>.</summary>
/// <param name="Lines">Every non-blank line that could be read, in order.</param>
/// <param name="Claims">The claims, with <c>given name</c> resolved against the block's definitions.</param>
/// <param name="Diagnostics">Every diagnostic, in source order.</param>
public sealed record ClaimBlockResult(
    IReadOnlyList<IClaimLine> Lines,
    IReadOnlyList<Claim> Claims,
    IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
/// Reads one-line claims: <c>inputs ── operation ──▶ outcome    given …    (x not called)    prose</c>. A claim splits
/// on the top-level <c>──</c> and <c>──▶</c>, outside brackets and string literals; after <c>──▶</c>, a run of four or
/// more spaces starts the next part, and <c>given</c> can repeat. Spaces before the arrows only align a table.
/// </summary>
public static class ClaimParser
{
    /// <summary>Reads one line: a claim, a definition, prose, or nothing for a blank line.</summary>
    /// <param name="text">The line, with any XML escaping already decoded.</param>
    /// <param name="start">The host position of <paramref name="text"/>'s first character.</param>
    /// <returns>
    /// <c>"Some(2) ── Map(x => x + 1) ──▶ Some(3)" ──▶ a claim</c>;
    /// <c>"(f = x => x)" ──▶ a definition</c>; <c>"every failure kept" ──▶ prose</c>.
    /// </returns>
    public static ClaimLineResult ParseLine(string text, Position start)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<Diagnostic> diagnostics = [];
        var line = new ClaimLineReader(text, 0, start, diagnostics).Read();
        return new ClaimLineResult(line, EquatableList.Of(diagnostics));
    }

    /// <summary>
    /// Reads a block of lines joined with <c>\n</c>, then resolves each <c>given name</c> against the block's
    /// definitions.
    /// </summary>
    /// <param name="text">The block.</param>
    /// <param name="start">The host position of <paramref name="text"/>'s first character; later lines start at column 1.</param>
    /// <returns>Every line, and the resolved claims.</returns>
    public static ClaimBlockResult ParseBlock(string text, Position start)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<Diagnostic> diagnostics = [];
        List<IClaimLine> lines = [];
        var offset = 0;
        var number = 0;
        foreach (var raw in text.Split('\n'))
        {
            var position = number == 0 ? start : new Position(start.Line + number, 1);
            if (new ClaimLineReader(raw, offset, position, diagnostics).Read() is { } line)
            {
                lines.Add(line);
            }

            offset += raw.Length + 1;
            number++;
        }

        var definitions = lines.OfType<ClaimDefinition>().ToList();
        var claims = lines.OfType<Claim>().Select(claim => Resolve(claim, definitions));
        return new ClaimBlockResult(EquatableList.Of(lines), EquatableList.Of(claims), EquatableList.Of(diagnostics));
    }

    /// <summary>Replaces each <c>given name</c> that names a definition with the definition's value.</summary>
    /// <param name="claim">The claim.</param>
    /// <param name="definitions">The definitions in scope.</param>
    /// <returns><c>given declined</c> with <c>(declined = f() == 1)</c> ──▶ <c>given f() == 1</c>, named <c>declined</c>.</returns>
    public static Claim Resolve(Claim claim, IEnumerable<ClaimDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(claim);
        var byName = new Dictionary<string, ClaimDefinition>(StringComparer.Ordinal);
        foreach (var definition in definitions ?? [])
        {
            byName[definition.Name.Text] = definition;
        }

        return claim with
        {
            Given = EquatableList.Of(claim.Given.Select(given =>
                given is GivenCondition { Name: null } condition && byName.TryGetValue(condition.Text.Text, out var found)
                    ? new GivenCondition(found.Value, found.Name.Text)
                    : given)),
        };
    }
}
