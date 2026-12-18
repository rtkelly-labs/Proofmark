using System.Text.RegularExpressions;

namespace Proofmark.Tool.Measuring;

/// <summary>What a token is, as the complexity report's lexer sorts them.</summary>
internal enum TokenKind
{
    /// <summary>A quoted string, <c>"…"</c> or <c>'…'</c>.</summary>
    String,

    /// <summary>A number, with any exponent and suffix.</summary>
    Number,

    /// <summary>An identifier.</summary>
    Identifier,

    /// <summary>An operator or punctuation: <c>--&gt;</c>, <c>--</c>, <c>=&gt;</c>, <c>(</c>, <c>.</c>, ….</summary>
    Operator,

    /// <summary>Any other character.</summary>
    Other,
}

/// <summary>One token of a claim line.</summary>
internal readonly record struct Token(TokenKind Kind, string Text, int Start)
{
    public bool Is(string text) => Text == text;

    public bool Opens => Text is "(" or "[" or "{";

    public bool Closes => Text is ")" or "]" or "}";
}

/// <summary>
/// The complexity report's reading of a claim line (research/complexity/claimlib.py): a regex lexer, not the engine's,
/// so the measures count what a reader sees, and the report's numbers come out the same.
/// </summary>
internal static partial class ClaimTokens
{
    /// <summary>A claim line's tokens, white space dropped.</summary>
    public static IReadOnlyList<Token> Lex(string text)
    {
        var tokens = new List<Token>();
        foreach (Match match in Lexer().Matches(text))
        {
            var kind = match.Groups["str"].Success ? TokenKind.String
                : match.Groups["num"].Success ? TokenKind.Number
                : match.Groups["id"].Success ? TokenKind.Identifier
                : match.Groups["op"].Success ? TokenKind.Operator
                : match.Groups["other"].Success ? TokenKind.Other
                : (TokenKind?)null;
            if (kind is { } found)
            {
                tokens.Add(new Token(found, match.Value, match.Index));
            }
        }

        return tokens;
    }

    /// <summary>A claim line split into its claim and its trailing note: the note starts at the first run of four spaces
    /// outside a string after the outcome arrow.</summary>
    public static (string Body, string Note) SplitNote(string line)
    {
        var inString = false;
        var quote = '\0';
        var seenArrow = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inString)
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == quote)
                {
                    inString = false;
                }
            }
            else if (c is '"' or '\'')
            {
                (inString, quote) = (true, c);
            }
            else if (string.CompareOrdinal(line, i, "-->", 0, 3) == 0)
            {
                seenArrow = true;
                i += 2;
            }
            else if (seenArrow && string.CompareOrdinal(line, i, "    ", 0, 4) == 0)
            {
                return (line[..i].TrimEnd(), line[i..].Trim());
            }
        }

        return (line, "");
    }

    /// <summary>A claim's input, call and outcome tokens: <c>input -- Call --&gt; outcome</c>, or <c>expr --&gt; outcome</c>
    /// with no call (null). With no outcome arrow, every token is input.</summary>
    public static (IReadOnlyList<Token> Input, IReadOnlyList<Token>? Call, IReadOnlyList<Token> Outcome) Parts(IReadOnlyList<Token> tokens)
    {
        var depth = 0;
        int? call = null;
        int? outcome = null;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Opens)
            {
                depth++;
            }
            else if (token.Closes)
            {
                depth--;
            }
            else if (depth == 0 && token.Is("--") && call is null)
            {
                call = i;
            }
            else if (depth == 0 && token.Is("-->") && outcome is null)
            {
                outcome = i;
            }
        }

        if (outcome is not { } at)
        {
            return (tokens, null, []);
        }

        return call is { } by && by < at
            ? ([.. tokens.Take(by)], [.. tokens.Skip(by + 1).Take(at - by - 1)], [.. tokens.Skip(at + 1)])
            : ([.. tokens.Take(at)], null, [.. tokens.Skip(at + 1)]);
    }

    [GeneratedRegex("""(?<ws>\s+)|(?<str>"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*')|(?<num>\d+(?:\.\d+)?(?:[eE][+-]?\d+)?[uUlLmMdDfF]?)|(?<id>[A-Za-z_][A-Za-z0-9_]*)|(?<op>-->|--|=>|==|!=|<=|>=|&&|\|\||\?\?|[-+*/%<>!?:.,()\[\]{}=&|^~@])|(?<other>.)""")]
    private static partial Regex Lexer();
}
