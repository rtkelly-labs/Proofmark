extern alias CelOracleTests;

using CelOracleTests::Proofmark.Cel.Tests.Oracle;
using Proofmark.Expressions;
using static Proofmark.Expressions.TokenKind;

namespace Proofmark.Claims.Tests.Oracle;

/// <summary>One host pass over token boundaries. All cuts are relative to the original UTF-16 text.</summary>
internal sealed class ClaimSlices
{
    private readonly string text;
    private readonly Source source;
    private readonly ISyntaxParser syntax;
    private readonly Frame frame = Frame.Empty();
    private readonly Token[] tokens;
    private readonly List<(int Start, int End, bool Outcome)> arrows = [];
    private readonly List<int> commas = [];
    private readonly List<int> gaps = [];
    private readonly bool definition;
    public bool IsProse => !definition && !arrows.Any(a => a.Outcome);

    public ClaimSlices(string text, ISyntaxParser syntax)
    {
        this.syntax = syntax;
        this.text = text;
        source = new(text);
        var scan = text;
        var lex = Lexer.Tokenize(source);
        while (lex.Diagnostics.FirstOrDefault(x => x.Code == "PM0102") is { } quote)
        {
            int p = quote.Span.Start;
            scan = scan[..p] + " " + scan[(p + 1)..];
            lex = Lexer.Tokenize(new Source(scan));
        }
        tokens = lex.Tokens.SkipLast(1).ToArray();
        int depth = 0;
        bool wrapped = tokens is [{ Kind: OpenParen }, { Kind: Identifier }, { Kind: Assign }, _, .., { Kind: CloseParen }];
        for (int i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            int start = token.Span.Start;
            if (depth == 0)
            {
                if (i > 0)
                {
                    wrapped = false;
                }

                if (i > 0 && start - tokens[i - 1].Span.End >= 4)
                {
                    gaps.Add(start);
                }

                if (token.Kind == Comma)
                {
                    commas.Add(start);
                }

                bool ascii = token.Kind == Minus;
                if ((ascii || token.Text == "─") && i + 1 < tokens.Length &&
                    tokens[i + 1].Text == token.Text && tokens[i + 1].Span.Start == start + 1)
                {
                    bool outcome = i + 2 < tokens.Length && tokens[i + 2].Span.Start == start + 2 &&
                        tokens[i + 2].Text == (ascii ? ">" : "▶");
                    int end = start + (outcome ? 3 : 2);
                    bool Edge(int p) => p < 0 || p >= text.Length || char.IsWhiteSpace(text[p]) || text[p] is '─' or '▶';
                    if (!ascii || Edge(start - 1) && Edge(end))
                    {
                        arrows.Add((start, end, outcome));
                        i += end - start - 1;
                    }
                }
            }
            if (token.Kind is OpenBracket or OpenParen or OpenBrace)
            {
                depth++;
            }

            if (token.Kind is CloseBracket or CloseParen or CloseBrace)
            {
                depth = Math.Max(0, depth - 1);
            }
        }
        definition = wrapped && depth == 0;
    }

    public Frame Read(Host host)
    {
        if (tokens.Length == 0 && string.IsNullOrWhiteSpace(text))
        {
            return frame;
        }

        int index = arrows.FindIndex(a => a.Outcome);
        if (host == Host.Then)
        {
            Outcome(0, text.Length);
            return frame;
        }
        if (host == Host.When)
        {
            if (index >= 0)
            {
                Error("PM0626", arrows[index].Start, arrows[index].End);
            }
            else if (arrows.Count > 1)
            {
                Error("PM0620", arrows[1].Start, arrows[1].End);
            }
            else if (arrows.Count == 0)
            {
                Add("operation", 0, text.Length);
            }
            else if (text[arrows[0].End..].Trim().Length == 0)
            {
                Error("PM0621", arrows[0].Start, arrows[0].End);
            }
            else
            {
                Inputs(arrows[0].Start);
                Add("operation", arrows[0].End, text.Length);
            }
            return frame;
        }
        if (host == Host.Given)
        {
            Given(0, text.Length);
            return frame;
        }
        if (index < 0)
        {
            if (definition)
            {
                Add("definition", tokens[2].Span.End, tokens[^1].Span.Start);
            }
            else
            {
                frame.Slices.Add(new("prose", text.Trim(), source.Locate(text.Length - text.TrimStart().Length)));
            }

            return frame;
        }
        var arrow = arrows[index];
        int op = index == 0 ? 0 : arrows[0].End;
        var parts = gaps.Where(p => p > arrow.End && text[arrow.End..p].Trim().Length > 0).Append(text.Length).ToArray();
        if (index > 1)
        {
            Error("PM0620", arrows[1].Start, arrows[1].End);
        }
        else if (text[op..arrow.Start].Trim().Length == 0)
        {
            Error("PM0621", arrow.Start, arrow.End);
        }
        else if (text[arrow.End..parts[0]].Trim().Length == 0)
        {
            Error("PM0622", arrow.Start, arrow.End);
        }
        else
        {
            if (index == 1)
            {
                Inputs(arrows[0].Start);
            }

            Add("operation", op, arrow.Start);
            for (int i = 1; i < parts.Length; i++)
            {
                Tail(parts[i - 1], parts[i]);
            }

            Outcome(arrow.End, parts[0]);
            frame.Slices.Sort((a, b) => a.At.Column.CompareTo(b.At.Column));
        }
        return frame;
    }

    private void Error(string code, int start, int end) => frame.Error(source, code, start, end - start);

    private void Inputs(int end)
    {
        int from = 0;
        foreach (var to in commas.Where(p => p < end).Append(end))
        {
            var chars = text[from..to];
            if (chars.Trim().Length == 0)
            {
                if (to != end)
                {
                    Error("PM0624", to, to + 1);
                    frame.Slices.Clear();
                }
                return;
            }
            var ts = Lexer.Tokenize(new Source(chars)).Tokens;
            if (ts is [{ Kind: Identifier }, { Kind: Colon } label, { Kind: not End }, ..])
            {
                from += label.Span.End;
            }

            Add("input", from, to);
            from = to + 1;
        }
    }

    private void Outcome(int from, int to)
    {
        string value = text[from..to].Trim();
        int start = text.IndexOf(value, from, StringComparison.Ordinal);
        if (value.StartsWith("throws ", StringComparison.Ordinal))
        {
            start += 7;
        }
        else if (value.EndsWith(" runs", StringComparison.Ordinal))
        {
            to = start + value.Length - 5;
        }

        Add("outcome", start, to);
    }

    private void Given(int from, int to)
    {
        var prior = arrows.FirstOrDefault(a => a.Outcome && a.Start >= from && a.End <= to);
        if (prior.Outcome)
        {
            if (text[from..prior.Start].Trim().Length == 0 || text[prior.End..to].Trim().Length == 0)
            {
                Error("PM0625", prior.Start, prior.End);
            }
            else
            {
                Add("prior", from, prior.Start);
                Add("expected", prior.End, to);
            }
        }
        else
        {
            var part = tokens.Where(t => t.Span.Start >= from && t.Span.End <= to).ToArray();
            if (part is [{ Kind: OpenParen }, { Kind: Identifier }, { Kind: Assign } eq, .., { Kind: CloseParen } close])
            {
                Add("condition", eq.Span.End, close.Span.Start);
            }
            else
            {
                Add("condition", from, to);
            }
        }
    }

    private void Tail(int from, int to)
    {
        var tail = text[from..to].TrimEnd();
        if (tail == "given")
        {
            Error("PM0623", from, from + 5);
        }
        else if (tail.StartsWith("given ", StringComparison.Ordinal))
        {
            Given(from + 5, to);
        }
        else if (tail is ['(', .., ')'])
        {
            if (tail.EndsWith(" runs)", StringComparison.Ordinal))
            {
                Error("PM0510", from, from + tail.Length);
            }

            if (tail.EndsWith(" not called)", StringComparison.Ordinal))
            {
                Add("callee", from + 1, from + tail.Length - 12);
            }

            if (tail.StartsWith("(await ", StringComparison.Ordinal))
            {
                Error("PM0511", from + 1, from + 6);
            }
        }
    }

    private void Add(string role, int start, int end)
    {
        string value = text[start..end].Trim();
        start = text.IndexOf(value, start, StringComparison.Ordinal);
        var at = source.Locate(start);
        frame.Slices.Add(new(role, value, at));
        var input = new Source(value, at.Line, at.Column);
        var ts = Lexer.Tokenize(input).Tokens;
        if (ts.FirstOrDefault(t => t.Kind == Identifier && t.Text is "async" or "await") is { Kind: Identifier } reserved)
        {
            frame.Diagnostics.Add(new("PM0511", reserved.Span, input.Locate(reserved.Span.Start)));
            return;
        }
        var parsed = syntax.Parse(input, role == "definition" ? Mode.Definition : Mode.Spec);
        if (!parsed.Succeeded && ts is [{ Kind: Identifier }, { Kind: Identifier }, ..])
        {
            frame.Diagnostics.Add(new("PM0602", new(0, value.Length), at));
        }
        else
        {
            foreach (var fault in parsed.Diagnostics)
            {
                frame.Diagnostics.Add(fault);
            }
        }
    }
}
