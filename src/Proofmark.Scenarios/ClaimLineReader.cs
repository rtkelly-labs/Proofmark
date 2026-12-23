using Proofmark.Expressions;
using Proofmark.Scenarios.Common;
using Proofmark.Scenarios.Gherkin;

namespace Proofmark.Scenarios;

/// <summary>
/// Splits one line into the parts of a claim, using slice 1's lexer so arrows inside string literals and brackets
/// don't count. An ASCII arrow is minus tokens (and a greater-than) joined, with white space around it; the Unicode
/// <c>─</c> and <c>▶</c> are characters the lexer doesn't know, so it gives each one an
/// <see cref="TokenKind.Unknown"/> token and reads on.
/// </summary>
/// <param name="text">The line.</param>
/// <param name="offset">Where the line starts in the text the caller passed, for spans.</param>
/// <param name="start">The host position of the line's first character.</param>
/// <param name="diagnostics">Where refusals go.</param>
/// <param name="parsed">
/// The text to lex and parse in place of <paramref name="text"/>, the same length: an outline step with its
/// placeholders blanked, <c>&lt;card&gt;</c> ──▶ <c> card </c>. Located text still comes from <paramref name="text"/>.
/// </param>
internal sealed class ClaimLineReader(
    string text,
    int offset,
    Position start,
    List<Diagnostic> diagnostics,
    string? parsed = null)
{
    private const int NoteGap = 4;

    private const string NotCalled = " not called";

    /// <summary>How many unclosed quotes a line may have before the rest of its quotes are read as lone characters too.</summary>
    private const int MostUnclosed = 100;

    /// <summary>The characters the lexer skips between tokens.</summary>
    private static readonly char[] Spaces = [' ', '\t', '\n', '\r', '\f'];

    /// <summary>The characters of the Unicode arrows, <c>─</c> and <c>▶</c>.</summary>
    private static readonly char[] UnicodeArrowCharacters = ClaimArrows.UnicodeOutcome.ToCharArray();

    private readonly string _parsed = parsed ?? text;

    private readonly IReadOnlyList<Token> _tokens = Split(parsed ?? text);

    /// <summary>
    /// The tokens a line splits on. A quote that opens a string never closed, like the apostrophe in the prose note
    /// <c>it's fine</c>, is read as a lone character, so it can't swallow the parts after it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The tokens, ending with <see cref="TokenKind.End"/>.</returns>
    public static IReadOnlyList<Token> Split(string text)
    {
        for (var found = 1; ; found++)
        {
            var lexed = Lexer.Tokenize(new Source(text));
            var unclosed = lexed.Diagnostics.FirstOrDefault(static d => d.Code == "PM0102");
            if (unclosed is null)
            {
                return lexed.Tokens;
            }

            var start = unclosed.Span.Start;
            var rest = text.Substring(start + 1);
            if (found == MostUnclosed)
            {
                rest = rest.Replace('\'', '`').Replace('"', '`');
            }

            text = $"{text.Substring(0, start)}`{rest}";
        }
    }

    /// <summary>A When step: <c>inputs -- operation</c>, or the operation alone.</summary>
    public ClaimWhen? ReadWhen()
    {
        var arrows = Arrows(0, _tokens.Count - 1);
        if (arrows.Find(arrow => arrow.Outcome) is { } outcome)
        {
            Refuse(
                "PM0626",
                $"a When has no outcome; move '{ClaimArrows.Outcome}' and what follows into a Then step",
                outcome.Start,
                outcome.End);
            return null;
        }

        if (arrows.Count > 1)
        {
            Refuse(
                "PM0620",
                $"a claim has one call under test, but this one has {arrows.Count} '{ClaimArrows.Call}'; " +
                "chain the calls in one operation, or move setup into a given",
                arrows[1].Start,
                arrows[1].End);
            return null;
        }

        if (arrows.Count == 0)
        {
            return new ClaimWhen(EquatableList<ClaimInput>.Empty, Expression(0, text.Length));
        }

        if (IsBlank(arrows[0].End, text.Length))
        {
            Refuse(
                "PM0621",
                $"the claim has no operation; write inputs {ClaimArrows.Call} operation {ClaimArrows.Outcome} expected",
                arrows[0].Start,
                arrows[0].End);
            return null;
        }

        return new ClaimWhen(EquatableList.Of(Inputs(arrows[0].Start)), Expression(arrows[0].End, text.Length));
    }

    /// <summary>A Given step: a condition, or a prior call <c>call --&gt; outcome</c>.</summary>
    public IClaimGiven? ReadGiven()
    {
        List<IClaimGiven> given = [];
        Given(0, (0, text.Length, 0), given);
        return given.Count == 0 ? null : given[0];
    }

    /// <summary>A Then step: <c>expected</c>, <c>throws T</c> or <c>call runs</c>.</summary>
    public IClaimOutcome ReadOutcome() => Outcome((0, text.Length, 0));

    /// <summary>A note step after the Then: <c>x not called</c>, or <see langword="null"/> when it is an outcome.</summary>
    public NotCalledNote? ReadNote()
    {
        var whole = Located(0, text.Length);
        return whole.Text.EndsWith(NotCalled, StringComparison.Ordinal)
            ? new NotCalledNote(whole, Expression(0, FirstNonBlank(0) + whole.Text.Length - NotCalled.Length))
            : null;
    }

    public IClaimLine? Read()
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var arrows = Arrows(0, _tokens.Count - 1);
        var outcome = arrows.FindIndex(arrow => arrow.Outcome);
        if (outcome < 0)
        {
            return (IClaimLine?)Definition() ?? new ClaimProse(Located(0, text.Length));
        }

        var arrow = arrows[outcome];
        var calls = arrows.GetRange(0, outcome);
        if (calls.Count > 1)
        {
            Refuse(
                "PM0620",
                $"a claim has one call under test, but this one has {calls.Count} '{ClaimArrows.Call}'; " +
                "chain the calls in one operation, or move setup into a given",
                calls[1].Start,
                calls[1].End);
            return null;
        }

        var operationStart = calls.Count == 1 ? calls[0].End : 0;
        if (IsBlank(operationStart, arrow.Start))
        {
            Refuse(
                "PM0621",
                $"the claim has no operation; write inputs {ClaimArrows.Call} operation {ClaimArrows.Outcome} expected",
                arrow.Start,
                arrow.End);
            return null;
        }

        var parts = Parts(arrow.Token + 1);
        if (IsBlank(parts[0].Start, parts[0].End))
        {
            Refuse("PM0622", $"the claim has nothing after '{ClaimArrows.Outcome}'; write the expected outcome", arrow.Start, arrow.End);
            return null;
        }

        var inputs = calls.Count == 1 ? Inputs(calls[0].Start) : [];
        var when = new ClaimWhen(EquatableList.Of(inputs), Expression(operationStart, arrow.Start));
        List<IClaimGiven> given = [];
        List<IClaimNote> notes = [];
        for (var i = 1; i < parts.Count; i++)
        {
            Tail(parts[i], given, notes);
        }

        var origin = new ClaimOrigin(
            new Position(start.Line, start.Column + FirstNonBlank(0)),
            null,
            null,
            null,
            EquatableList<Tag>.Empty,
            EquatableList<Tag>.Empty,
            EquatableList<Tag>.Empty);
        return new Claim(
            origin,
            EquatableList.Of(given),
            when,
            EquatableList.Of([Outcome(parts[0])]),
            EquatableList.Of(notes),
            EquatableList<ClaimExamples>.Empty);
    }

    /// <summary>
    /// The top-level arrows among tokens <paramref name="from"/> up to <paramref name="to"/>, in either spelling (see
    /// <see cref="ClaimArrows"/>).
    /// </summary>
    private List<Arrow> Arrows(int from, int to)
    {
        List<Arrow> arrows = [];
        var depth = 0;
        for (var i = from; i < to; i++)
        {
            depth = Nest(depth, _tokens[i].Kind);
            if (depth == 0 && (UnicodeArrow(i) ?? AsciiArrow(i)) is { } arrow)
            {
                arrows.Add(arrow);
                i = arrow.Token;
            }
        }

        return arrows;
    }

    /// <summary><c>──</c> or <c>──▶</c> from the token at <paramref name="i"/>, its characters joined.</summary>
    private Arrow? UnicodeArrow(int i)
    {
        if (!Is(i, "─") || !Is(i + 1, "─") || !Joined(i, i + 1))
        {
            return null;
        }

        var outcome = Is(i + 2, "▶") && Joined(i + 1, i + 2);
        return Spanning(i, outcome ? i + 2 : i + 1, outcome);
    }

    /// <summary>
    /// <c>--</c> or <c>--&gt;</c> from the token at <paramref name="i"/>, its characters joined and white space (or the
    /// line's edge) on both sides, so <c>1--2</c> stays CEL. The sides are read in the text as written, not with an
    /// outline's placeholders blanked.
    /// </summary>
    private Arrow? AsciiArrow(int i)
    {
        if (!IsKind(i, TokenKind.Minus) || !IsKind(i + 1, TokenKind.Minus) || !Joined(i, i + 1))
        {
            return null;
        }

        var outcome = IsKind(i + 2, TokenKind.Greater) && Joined(i + 1, i + 2);
        var arrow = Spanning(i, outcome ? i + 2 : i + 1, outcome);
        return (arrow.Start == 0 || IsEdge(text[arrow.Start - 1])) && (arrow.End == text.Length || IsEdge(text[arrow.End]))
            ? arrow
            : null;
    }

    private Arrow Spanning(int first, int last, bool outcome) => new(_tokens[first].Span.Start, _tokens[last].Span.End, outcome, last);

    /// <summary>
    /// The parts after <c>--&gt;</c>: the outcome, then each note or given, split where four or more spaces separate two
    /// top-level tokens.
    /// </summary>
    private List<(int Start, int End, int FirstToken)> Parts(int firstToken)
    {
        List<(int Start, int End, int FirstToken)> parts = [];
        var partStart = _tokens[firstToken - 1].Span.End;
        var partToken = firstToken;
        var depth = 0;
        for (var i = firstToken; i < _tokens.Count - 1; i++)
        {
            if (depth == 0 && i > firstToken && _tokens[i].Span.Start - _tokens[i - 1].Span.End >= NoteGap)
            {
                parts.Add((partStart, _tokens[i - 1].Span.End, partToken));
                partStart = _tokens[i].Span.Start;
                partToken = i;
            }

            depth = Nest(depth, _tokens[i].Kind);
        }

        parts.Add((partStart, text.Length, partToken));
        return parts;
    }

    private void Tail((int Start, int End, int FirstToken) part, List<IClaimGiven> given, List<IClaimNote> notes)
    {
        var first = _tokens[part.FirstToken];
        if (first is { Kind: TokenKind.Identifier, Text: "given" })
        {
            if (IsBlank(first.Span.End, part.End))
            {
                Refuse(
                    "PM0623",
                    "'given' needs a condition, e.g. given _payments.Charge(card, amount) == Err(Declined)",
                    first.Span.Start,
                    first.Span.End);
                return;
            }

            // Stryker disable once Arithmetic : starting a token earlier reaches the previous part's last token, which can't open a bracket (the gap would not have split) or start an arrow
            Given(first.Span.End, (part.Start, part.End, part.FirstToken + 1), given);
            return;
        }

        var whole = Located(part.Start, part.End);
        var inner = whole.Text.Length > 1 && whole.Text[0] == '(' && whole.Text[whole.Text.Length - 1] == ')'
            ? whole.Text.Substring(1, whole.Text.Length - 2).Trim()
            : null;
        if (inner is not null && inner.StartsWith("await ", StringComparison.Ordinal))
        {
            var awaited = FirstNonBlank(FirstNonBlank(part.Start) + 1);
            _ = Expression(awaited, awaited + inner.Length);
            return;
        }

        if (inner is not null && inner.EndsWith(" runs", StringComparison.Ordinal))
        {
            Refuse(
                "PM0510",
                $"notes are prose or (x not called); move '{Excerpt.Of(inner)}' to the outcome",
                part.Start,
                part.End);
            return;
        }

        if (inner is not null && inner.EndsWith(NotCalled, StringComparison.Ordinal))
        {
            var calleeStart = FirstNonBlank(FirstNonBlank(part.Start) + 1);
            var callee = Located(calleeStart, calleeStart + inner.Length - NotCalled.Length);
            if (!IsProse(callee))
            {
                notes.Add(new NotCalledNote(whole, Read(callee)));
                return;
            }
        }

        notes.Add(new ProseNote(whole));
    }

    /// <summary>The Given from <paramref name="from"/>: tokens from <c>part.FirstToken</c> up to <c>part.End</c>.</summary>
    private void Given(int from, (int Start, int End, int FirstToken) part, List<IClaimGiven> given)
    {
        var last = part.FirstToken;
        while (_tokens[last].Span.Start < part.End)
        {
            last++;
        }

        var whole = Located(from, part.End);
        var arrow = Arrows(part.FirstToken, last).Find(found => found.Outcome);
        if (arrow is null)
        {
            given.Add(Named(part.FirstToken, last - 1) is { } named
                ? new GivenCondition(Read(Located(named.From, named.To), definition: true), named.Name.Text)
                : new GivenCondition(Read(whole), null));
            return;
        }

        if (IsBlank(from, arrow.Start) || IsBlank(arrow.End, part.End))
        {
            Refuse(
                "PM0625",
                $"a prior call needs a call and its outcome, e.g. given createPet(pet) {ClaimArrows.Outcome} Created",
                arrow.Start,
                arrow.End);
            return;
        }

        given.Add(new GivenPriorCall(whole, Expression(from, arrow.Start), Expression(arrow.End, part.End)));
    }

    private IClaimOutcome Outcome((int Start, int End, int FirstToken) part)
    {
        var whole = Located(part.Start, part.End);
        var first = _tokens[part.FirstToken];
        if (first is { Kind: TokenKind.Identifier, Text: "throws" } && !IsBlank(first.Span.End, part.End))
        {
            return new ThenThrows(whole, Expression(first.Span.End, part.End));
        }

        const string Runs = " runs";
        return whole.Text.EndsWith(Runs, StringComparison.Ordinal)
            ? new ThenRuns(whole, Expression(part.Start, FirstNonBlank(part.Start) + whole.Text.Length - Runs.Length))
            : new ThenValue(Read(whole));
    }

    /// <summary>The inputs before <c>--</c>, split at top-level commas.</summary>
    private List<ClaimInput> Inputs(int end)
    {
        List<ClaimInput> inputs = [];
        var depth = 0;
        var from = 0;
        var fromToken = 0;
        // Stryker disable once Equality : the token at the end is the arrow, never a comma
        for (var i = 0; _tokens[i].Span.Start < end; i++)
        {
            if (depth == 0 && _tokens[i].Kind == TokenKind.Comma)
            {
                if (IsBlank(from, _tokens[i].Span.Start))
                {
                    Refuse("PM0624", $"an input is missing before this comma; write inputs as a, b {ClaimArrows.Call} operation", _tokens[i].Span.Start, _tokens[i].Span.End);
                    return [];
                }

                inputs.Add(Input(fromToken, from, _tokens[i].Span.Start));
                from = _tokens[i].Span.End;
                fromToken = i + 1;
            }

            depth = Nest(depth, _tokens[i].Kind);
        }

        if (!IsBlank(from, end))
        {
            inputs.Add(Input(fromToken, from, end));
        }

        return inputs;
    }

    /// <summary>
    /// An input from <paramref name="from"/> up to <paramref name="to"/>, its first token at <paramref name="first"/>:
    /// <c>seed: 10</c> or a value. The caller gives the token, so a line of many inputs is read once, not once per input
    /// (security finding GEN-5).
    /// </summary>
    private ClaimInput Input(int first, int from, int to)
    {
        var name = _tokens[first];
        var colon = _tokens[first + 1];
        return name.Kind == TokenKind.Identifier && colon.Kind == TokenKind.Colon && !IsBlank(colon.Span.End, to)
            ? new ClaimInput(Located(name.Span.Start, name.Span.End), Expression(colon.Span.End, to))
            : new ClaimInput(null, Expression(from, to));
    }

    /// <summary>A <c>(name = value)</c> line, or <see langword="null"/>.</summary>
    private ClaimDefinition? Definition() =>
        Named(0, _tokens.Count - 2) is { } named
            ? new ClaimDefinition(Located(named.Name.Span.Start, named.Name.Span.End), Read(Located(named.From, named.To), definition: true))
            : null;

    /// <summary>
    /// <c>(name = value)</c> from the token at <paramref name="open"/> to the one at <paramref name="close"/>, its
    /// brackets matching: the name, and where the value starts and ends; or <see langword="null"/>.
    /// </summary>
    private (Token Name, int From, int To)? Named(int open, int close)
    {
        if (close - open < 4 || _tokens[open].Kind != TokenKind.OpenParen || _tokens[open + 1].Kind != TokenKind.Identifier ||
            _tokens[open + 2].Kind != TokenKind.Assign || _tokens[close].Kind != TokenKind.CloseParen)
        {
            return null;
        }

        var depth = 0;
        for (var i = open; i < close; i++)
        {
            depth = Nest(depth, _tokens[i].Kind);
            if (depth == 0)
            {
                return null;
            }
        }

        return (_tokens[open + 1], _tokens[open + 2].Span.End, _tokens[close].Span.Start);
    }

    private ClaimText Expression(int from, int to) => Read(Located(from, to));

    private ClaimText Read(ClaimText located, bool definition = false) =>
        ExpressionReader.Read(located, diagnostics, _parsed.Substring(located.Span.Start - offset, located.Text.Length), definition);

    /// <summary>
    /// The text from <paramref name="from"/> up to <paramref name="to"/>, trimmed, with its span and position. Every
    /// caller has checked the range is not blank.
    /// </summary>
    private ClaimText Located(int from, int to)
    {
        while (IsSpace(text[from]))
        {
            from++;
        }

        while (IsSpace(text[to - 1]))
        {
            to--;
        }

        return new ClaimText(
            text.Substring(from, to - from),
            new Span(offset + from, offset + to),
            new Position(start.Line, start.Column + from),
            null);
    }

    /// <summary>Whether a note's subject is words, as in <c>(second step not called)</c>: two names in a row.</summary>
    private static bool IsProse(ClaimText located)
    {
        var tokens = Lexer.Tokenize(new Source(located.Text)).Tokens;
        return tokens[0].Kind == TokenKind.Identifier && tokens[1].Kind == TokenKind.Identifier;
    }

    private int FirstNonBlank(int from)
    {
        while (from < text.Length && IsSpace(text[from]))
        {
            from++;
        }

        return from;
    }

    private bool IsBlank(int from, int to) => FirstNonBlank(from) >= to;

    private void Refuse(string code, string message, int from, int to) =>
        diagnostics.Add(new Diagnostic(code, message, new Source(text, start.Line, start.Column), new Span(from, to)));

    private bool Is(int index, string unknown) => IsKind(index, TokenKind.Unknown) && _tokens[index].Text == unknown;

    /// <summary>
    /// Whether the token at <paramref name="index"/> is of <paramref name="kind"/>. An arrow's next token is read only
    /// after a token that is not <see cref="TokenKind.End"/>, so the index is always inside the list.
    /// </summary>
    private bool IsKind(int index, TokenKind kind) => _tokens[index].Kind == kind;

    private bool Joined(int left, int right) => _tokens[left].Span.End == _tokens[right].Span.Start;

    /// <summary>
    /// Whether <paramref name="c"/> can sit beside an ASCII arrow: white space, or a Unicode arrow's character, so
    /// <c>a ──-- f()</c> has two arrows and no operation starts with <c>-- </c> that a printed line would split.
    /// </summary>
    internal static bool IsEdge(char c) => IsSpace(c) || Array.IndexOf(UnicodeArrowCharacters, c) >= 0;

    /// <summary>Whether the lexer skips <paramref name="c"/> between tokens.</summary>
    private static bool IsSpace(char c) => Array.IndexOf(Spaces, c) >= 0;

    /// <summary>The bracket depth after a token of <paramref name="kind"/>.</summary>
    public static int Nest(int depth, TokenKind kind) => kind switch
    {
        TokenKind.OpenParen or TokenKind.OpenBracket or TokenKind.OpenBrace => depth + 1,
        TokenKind.CloseParen or TokenKind.CloseBracket or TokenKind.CloseBrace when depth > 0 => depth - 1,
        _ => depth,
    };

    /// <summary>A top-level arrow: <c>--</c>, or <c>--&gt;</c> when <see cref="Outcome"/>.</summary>
    private sealed record Arrow(int Start, int End, bool Outcome, int Token);
}
