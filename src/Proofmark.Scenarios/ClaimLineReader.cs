using Proofmark.Expressions;
using Proofmark.Scenarios.Gherkin;

namespace Proofmark.Scenarios;

/// <summary>
/// Splits one line into the parts of a claim, using slice 1's lexer so arrows inside string literals and brackets
/// don't count. The arrows <c>─</c> and <c>▶</c> are characters the lexer doesn't know; it gives each one an
/// <see cref="TokenKind.Unknown"/> token and reads on.
/// </summary>
/// <param name="text">The line.</param>
/// <param name="offset">Where the line starts in the text the caller passed, for spans.</param>
/// <param name="start">The host position of the line's first character.</param>
/// <param name="diagnostics">Where refusals go.</param>
internal sealed class ClaimLineReader(string text, int offset, Position start, List<Diagnostic> diagnostics)
{
    private const int NoteGap = 4;

    private readonly IReadOnlyList<Token> _tokens = Lexer.Tokenize(new Source(text)).Tokens;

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
                $"a claim has one call under test, but this one has {calls.Count} '──' before '──▶'; " +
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
                "the claim has no operation before '──▶'; write inputs ── operation ──▶ expected",
                arrow.Start,
                arrow.End);
            return null;
        }

        var parts = Parts(arrow.Token + 1);
        if (IsBlank(parts[0].Start, parts[0].End))
        {
            Refuse("PM0622", "the claim has nothing after '──▶'; write the expected outcome", arrow.Start, arrow.End);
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

    /// <summary>The top-level <c>──</c> and <c>──▶</c> among tokens <paramref name="from"/> up to <paramref name="to"/>.</summary>
    private List<Arrow> Arrows(int from, int to)
    {
        List<Arrow> arrows = [];
        var depth = 0;
        for (var i = from; i < to; i++)
        {
            depth = Nest(depth, _tokens[i].Kind);
            if (depth == 0 && Is(i, "─") && Is(i + 1, "─") && Joined(i, i + 1))
            {
                var outcome = Is(i + 2, "▶") && Joined(i + 1, i + 2);
                var last = outcome ? i + 2 : i + 1;
                arrows.Add(new Arrow(_tokens[i].Span.Start, _tokens[last].Span.End, outcome, last));
                i = last;
            }
        }

        return arrows;
    }

    /// <summary>
    /// The parts after <c>──▶</c>: the outcome, then each note or given, split where four or more spaces separate two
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
            Given(first, part, given);
            return;
        }

        var whole = Located(part.Start, part.End);
        var inner = whole.Text.Length > 1 && whole.Text[0] == '(' && whole.Text[whole.Text.Length - 1] == ')'
            ? whole.Text.Substring(1, whole.Text.Length - 2).Trim()
            : null;
        if (inner is not null && inner.EndsWith(" runs", StringComparison.Ordinal))
        {
            Refuse(
                "PM0510",
                $"notes are prose or (x not called); move '{Strings.Quote(inner)}' to the outcome",
                part.Start,
                part.End);
            return;
        }

        const string NotCalled = " not called";
        if (inner is not null && inner.EndsWith(NotCalled, StringComparison.Ordinal))
        {
            var calleeStart = FirstNonBlank(FirstNonBlank(part.Start) + 1);
            var callee = Expression(calleeStart, calleeStart + inner.Length - NotCalled.Length);
            notes.Add(new NotCalledNote(whole, callee));
            return;
        }

        notes.Add(new ProseNote(whole));
    }

    private void Given(Token keyword, (int Start, int End, int FirstToken) part, List<IClaimGiven> given)
    {
        if (IsBlank(keyword.Span.End, part.End))
        {
            Refuse(
                "PM0623",
                "'given' needs a condition, e.g. given _payments.Charge(card, amount) == Err(Declined)",
                keyword.Span.Start,
                keyword.Span.End);
            return;
        }

        var last = part.FirstToken;
        while (last + 1 < _tokens.Count - 1 && _tokens[last + 1].Span.Start < part.End)
        {
            last++;
        }

        var whole = Located(keyword.Span.End, part.End);
        var arrow = Arrows(part.FirstToken + 1, last + 1).Find(found => found.Outcome);
        if (arrow is null)
        {
            given.Add(new GivenCondition(ExpressionReader.Read(whole, diagnostics), null));
            return;
        }

        if (IsBlank(keyword.Span.End, arrow.Start) || IsBlank(arrow.End, part.End))
        {
            Refuse(
                "PM0625",
                "a prior call needs a call and its outcome, e.g. given createPet(pet) ──▶ Created",
                arrow.Start,
                arrow.End);
            return;
        }

        given.Add(new GivenPriorCall(whole, Expression(keyword.Span.End, arrow.Start), Expression(arrow.End, part.End)));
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
            : new ThenValue(ExpressionReader.Read(whole, diagnostics));
    }

    /// <summary>The inputs before <c>──</c>, split at top-level commas.</summary>
    private List<ClaimText> Inputs(int end)
    {
        List<ClaimText> inputs = [];
        var depth = 0;
        var from = 0;
        for (var i = 0; _tokens[i].Span.Start < end; i++)
        {
            if (depth == 0 && _tokens[i].Kind == TokenKind.Comma)
            {
                if (IsBlank(from, _tokens[i].Span.Start))
                {
                    Refuse("PM0624", "an input is missing before this comma; write inputs as a, b ── operation", _tokens[i].Span.Start, _tokens[i].Span.End);
                    return [];
                }

                inputs.Add(Expression(from, _tokens[i].Span.Start));
                from = _tokens[i].Span.End;
            }

            depth = Nest(depth, _tokens[i].Kind);
        }

        if (!IsBlank(from, end))
        {
            inputs.Add(Expression(from, end));
        }

        return inputs;
    }

    /// <summary>A <c>(name = value)</c> line, or <see langword="null"/>.</summary>
    private ClaimDefinition? Definition()
    {
        var first = _tokens[0];
        if (first.Kind != TokenKind.OpenParen || _tokens.Count < 6)
        {
            return null;
        }

        var name = _tokens[1];
        var assign = _tokens[2];
        var close = _tokens[_tokens.Count - 2];
        if (name.Kind != TokenKind.Identifier || assign.Kind != TokenKind.Assign || close.Kind != TokenKind.CloseParen)
        {
            return null;
        }

        return new ClaimDefinition(
            Located(name.Span.Start, name.Span.End),
            Expression(assign.Span.End, close.Span.Start));
    }

    private ClaimText Expression(int from, int to) => ExpressionReader.Read(Located(from, to), diagnostics);

    /// <summary>
    /// The text from <paramref name="from"/> up to <paramref name="to"/>, trimmed, with its span and position. Every
    /// caller has checked the range is not blank.
    /// </summary>
    private ClaimText Located(int from, int to)
    {
        while (char.IsWhiteSpace(text[from]))
        {
            from++;
        }

        while (char.IsWhiteSpace(text[to - 1]))
        {
            to--;
        }

        return new ClaimText(
            text.Substring(from, to - from),
            new Span(offset + from, offset + to),
            new Position(start.Line, start.Column + from),
            null);
    }

    private int FirstNonBlank(int from)
    {
        while (from < text.Length && char.IsWhiteSpace(text[from]))
        {
            from++;
        }

        return from;
    }

    private bool IsBlank(int from, int to) => FirstNonBlank(from) >= to;

    private void Refuse(string code, string message, int from, int to) =>
        diagnostics.Add(new Diagnostic(code, message, new Source(text, start.Line, start.Column), new Span(from, to)));

    private bool Is(int index, string unknown) =>
        index < _tokens.Count && _tokens[index].Kind == TokenKind.Unknown && _tokens[index].Text == unknown;

    private bool Joined(int left, int right) => _tokens[left].Span.End == _tokens[right].Span.Start;

    private static int Nest(int depth, TokenKind kind) => kind switch
    {
        TokenKind.OpenParen or TokenKind.OpenBracket or TokenKind.OpenBrace => depth + 1,
        TokenKind.CloseParen or TokenKind.CloseBracket or TokenKind.CloseBrace when depth > 0 => depth - 1,
        _ => depth,
    };

    /// <summary>A top-level arrow: <c>──</c>, or <c>──▶</c> when <see cref="Outcome"/>.</summary>
    private sealed record Arrow(int Start, int End, bool Outcome, int Token);
}
