using Proofmark.Expressions;
using Proofmark.Scenarios.Common;

namespace Proofmark.Scenarios;

/// <summary>
/// A line of a claim block: a <see cref="Claim"/>, a <see cref="ClaimDefinition"/> or <see cref="ClaimProse"/>.
/// </summary>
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

/// <summary>A line with no top-level <c>--&gt;</c> that is not a definition: prose for the reader.</summary>
public sealed record ClaimProse : IClaimLine
{
    internal ClaimProse(ClaimText text)
    {
        Text = text;
    }

    /// <summary>The line, trimmed.</summary>
    public ClaimText Text { get; }

    /// <summary>Where the prose starts.</summary>
    public Position Location => Text.Position;
}

/// <summary>The outcome of <see cref="ClaimParser.ParseLine"/>.</summary>
public sealed record ClaimLineResult
{
    internal ClaimLineResult(IClaimLine? line, IReadOnlyList<Diagnostic> diagnostics)
    {
        Line = line;
        Diagnostics = EquatableList.Of(diagnostics);
    }

    /// <summary>The line, or <see langword="null"/> for a blank line or a claim too malformed to read.</summary>
    public IClaimLine? Line { get; }

    /// <summary>Every diagnostic, in source order.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
}

/// <summary>The outcome of <see cref="ClaimParser.ParseBlock"/>.</summary>
public sealed record ClaimBlockResult
{
    internal ClaimBlockResult(IReadOnlyList<IClaimLine> lines, IReadOnlyList<Claim> claims, IReadOnlyList<Diagnostic> diagnostics)
    {
        Lines = EquatableList.Of(lines);
        Claims = EquatableList.Of(claims);
        Diagnostics = EquatableList.Of(diagnostics);
    }

    /// <summary>Every non-blank line that could be read, in order.</summary>
    public IReadOnlyList<IClaimLine> Lines { get; }

    /// <summary>The claims, with <c>given name</c> resolved against the block's definitions.</summary>
    public IReadOnlyList<Claim> Claims { get; }

    /// <summary>Every diagnostic, in source order.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
}

/// <summary>
/// Reads one-line claims: <c>inputs -- operation --&gt; outcome    given …    (x not called)    prose</c>. A claim splits
/// on the top-level <c>--</c> and <c>--&gt;</c>, outside brackets and string literals; each needs white space on both
/// sides, since <c>1--2</c> is CEL. The Unicode <c>──</c> and <c>──▶</c> are read too. After the outcome arrow, a run
/// of four or more spaces starts the next part, and <c>given</c> can repeat. Spaces before the arrows only align a
/// table.
/// </summary>
public static class ClaimParser
{
    /// <summary>Reads one line: a claim, a definition, prose, or nothing for a blank line.</summary>
    /// <param name="text">The line, with any XML escaping already decoded.</param>
    /// <param name="start">The host position of <paramref name="text"/>'s first character.</param>
    /// <returns>
    /// <c>"Some(2) -- Map(x => x + 1) --&gt; Some(3)" ──▶ a claim</c>;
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
    /// <param name="cancellationToken">Checked before each line.</param>
    /// <returns>Every line, and the resolved claims.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static ClaimBlockResult ParseBlock(string text, Position start, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<Diagnostic> diagnostics = [];
        List<IClaimLine> lines = [];
        var block = new Source(text, start.Line, start.Column);
        var defined = new Dictionary<string, ClaimDefinition>(StringComparer.Ordinal);
        var offset = 0;
        var number = 0;
        foreach (var raw in text.Split('\n'))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var position = number == 0 ? start : new Position(start.Line + number, 1);
            var mark = diagnostics.Count;
            if (new ClaimLineReader(raw, offset, position, diagnostics).Read() is { } line)
            {
                lines.Add(line);
                if (line is ClaimDefinition definition)
                {
                    Define(definition, defined, block, diagnostics, mark);
                }
            }

            offset += raw.Length + 1;
            number++;
        }

        var definitions = lines.OfType<ClaimDefinition>().ToList();
        var claims = lines.OfType<Claim>().Select(claim => Resolve(claim, definitions));
        return new ClaimBlockResult(EquatableList.Of(lines), EquatableList.Of(claims), EquatableList.Of(diagnostics));
    }

    /// <summary>
    /// Replaces each <c>given name</c> that names a definition with the definition's value. When two definitions share
    /// a name, the first stands; <see cref="ParseBlock"/> refuses the second (PM0628).
    /// </summary>
    /// <param name="claim">The claim.</param>
    /// <param name="definitions">The definitions in scope, in source order.</param>
    /// <returns><c>given declined</c> with <c>(declined = f() == 1)</c> ──▶ <c>given f() == 1</c>, named <c>declined</c>.</returns>
    public static Claim Resolve(Claim claim, IEnumerable<ClaimDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(claim);
        var byName = new Dictionary<string, ClaimDefinition>(StringComparer.Ordinal);
        foreach (var definition in definitions ?? [])
        {
            if (!byName.ContainsKey(definition.Name.Text))
            {
                byName[definition.Name.Text] = definition;
            }
        }

        return claim with
        {
            Given = EquatableList.Of(claim.Given.Select(given =>
                given is GivenCondition { Name: null } condition && byName.TryGetValue(condition.Text.Text, out var found)
                    ? new GivenCondition(found.Value, found.Name.Text)
                    : given)),
        };
    }

    /// <summary>
    /// Records a definition, refusing a name the block already defines (PM0628) before the line's other errors. The
    /// first definition's place is <see cref="Diagnostic.Related"/>, for the host to name.
    /// </summary>
    private static void Define(
        ClaimDefinition definition,
        Dictionary<string, ClaimDefinition> defined,
        Source block,
        List<Diagnostic> diagnostics,
        int mark)
    {
        var name = definition.Name;
        if (!defined.TryGetValue(name.Text, out var first))
        {
            defined[name.Text] = definition;
            return;
        }

        diagnostics.Insert(mark, new Diagnostic(
            "PM0628",
            block,
            name.Span,
            first.Name.Span,
            at => $"'{Strings.Quote(name.Text)}' is already defined at {at}; give each definition its own name"));
    }
}
