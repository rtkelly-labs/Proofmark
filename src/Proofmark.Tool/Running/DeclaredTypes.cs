using System.Text.RegularExpressions;

namespace Proofmark.Tool.Running;

/// <summary>
/// The parameter types a declaration lists, whichever side of the name its language writes them:
/// <code>
/// String of(final long x)              ──▶ final long
/// def of(self, x: int = 3) -> str:     ──▶ int
/// function of(x: string): string;      ──▶ string
/// </code>
/// </summary>
internal static partial class DeclaredTypes
{
    /// <summary>The types in the brackets after a member's name, which ends at <paramref name="at"/>, each in every way it may
    /// be read, the likeliest last; null when no brackets follow.</summary>
    public static IReadOnlyList<IReadOnlyList<string>>? After(string declaration, int at)
    {
        var generic = Generic().Match(declaration, at);
        at = generic.Index + generic.Length;
        if (at >= declaration.Length || declaration[at] != '(')
        {
            return null;
        }

        return [.. Split(Split(declaration[(at + 1)..], ')')[0], ',').Select(static text => text.Trim()).Where(static text => !Untyped().IsMatch(text)).Select(Types)];
    }

    private static IReadOnlyList<string> Types(string parameter)
    {
        var given = Split(parameter, '=')[0].Trim();
        var parts = Split(given.Replace("::", "..", StringComparison.Ordinal), ':');
        if (parts.Count > 1)
        {
            return [given[(parts[0].Length + 1)..].Trim()];
        }

        // A name alone may be Python's parameter or C++'s type, and a last word its name or a part of its type.
        var name = LastName().Match(given);
        return !name.Success ? [given] : name.Index == 0 ? ["", given] : [given, given[..name.Index].Trim()];
    }

    /// <summary>The text cut at each <paramref name="separator"/> outside brackets and strings.</summary>
    private static List<string> Split(string text, char separator)
    {
        var parts = new List<string>();
        var (depth, start, quote) = (0, 0, '\0');
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                i += c == '\\' ? 1 : 0;
                quote = c == quote ? '\0' : quote;
            }
            else if (c == separator && depth == 0 && !text.AsSpan(i).StartsWith("=>"))
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else
            {
                // The arrow of a function's type closes nothing.
                depth += c is '(' or '[' or '{' or '<' ? 1 : c is ')' or ']' or '}' || (c == '>' && i > 0 && text[i - 1] is not ('=' or '-')) ? -1 : 0;
            }
        }

        parts.Add(text[start..]);
        return parts;
    }

    [GeneratedRegex(@"\G\s*(?:<[^()]*>)?\s*")]
    private static partial Regex Generic();

    // No argument of a claim's: a receiver, Python's separators and keywords, C++'s empty list.
    [GeneratedRegex(@"^(?:|&?(?:mut\s+)?self|cls|this\s*:.*|[\w.]+\s+this|\*|/|\*\*.*|void)$")]
    private static partial Regex Untyped();

    [GeneratedRegex(@"(?<![\w.:])(?!(?:int|long|short|char|double|float|bool|signed|unsigned)$)[\p{L}_$][\w$]*$")]
    private static partial Regex LastName();
}
