using Proofmark.Claims.Headers;

namespace Proofmark.Claims.Tests.Oracle;

/// <summary>Predictive recognizer. A rank token includes the commas and closing bracket.
/// The remaining '[' always starts a nonempty sequence of type arguments.</summary>
internal sealed class HeaderOracle(string text)
{
    private int index;
    private char Current => index < text.Length ? text[index] : '\0';

    public static bool Accepts(string text)
    {
        var p = new HeaderOracle(text);
        return p.Member() && p.index == text.Length;
    }

    public static bool Compare(string text, bool type = false)
    {
        var parser = new HeaderOracle(text);
        bool accepted = (type ? parser.Type() : parser.Member()) && parser.index == text.Length;
        var actual = type ? ClaimTypeName.Parse(text, out _)?.ToString() : ClaimsHeader.Parse(text, out _)?.ToString();
        if (accepted != (actual != null) || accepted && Compact(text) != Compact(actual!))
        {
            throw new InvalidOperationException($"Header/type disagreement for [{text}] at {parser.index}, actual [{actual}]");
        }

        return accepted;
    }

    private static string Compact(string s) => s.Replace(" ", "", StringComparison.Ordinal);
    private void Space()
    {
        while (Current == ' ')
        {
            index++;
        }
    }

    private bool Eat(char c)
    {
        if (Current != c)
        {
            return false;
        }

        index++;
        return true;
    }

    private string Word()
    {
        int start = index;
        if (Current == '_' || char.IsLetter(Current))
        {
            while (Current == '_' || char.IsLetterOrDigit(Current))
            {
                index++;
            }
        }

        return text[start..index];
    }

    private bool Sequence(char close)
    {
        do
        {
            if (!Type())
            {
                return false;
            }
        } while (Eat(','));
        return Eat(close);
    }

    private bool Type()
    {
        Space();
        string name = Word();
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        if (name != "_")
        {
            while (Eat('.'))
            {
                if (string.IsNullOrEmpty(Word()))
                {
                    return false;
                }
            }

            Space();
            if (Current == '[' && !RankAhead())
            {
                index++;
                if (!Sequence(']'))
                {
                    return false;
                }
            }
        }
        Space();
        while (Current == '?' || RankAhead())
        {
            if (!Eat('?'))
            {
                index += text.AsSpan(index).IndexOf(']') + 1;
            }

            Space();
        }
        return true;
    }

    private bool RankAhead()
    {
        if (Current != '[')
        {
            return false;
        }

        int end = index + 1;
        while (end < text.Length && text[end] == ',')
        {
            end++;
        }

        return end < text.Length && text[end] == ']';
    }

    private bool Member()
    {
        for (int segment = 0; ; segment++)
        {
            string name = Word();
            if (name is "" or "_")
            {
                return false;
            }

            Space();
            if (segment > 0 && name is "implicit" or "explicit")
            {
                if (Word() != "operator" || !Type())
                {
                    return false;
                }

                break;
            }
            if (segment > 0 && name == "operator")
            {
                var op = ">>> == != <= >= ++ -- << >> true false + - * / % < > ! ~ & | ^"
                    .Split(' ').FirstOrDefault(s => text.AsSpan(index).StartsWith(s, StringComparison.Ordinal));
                if (op == null)
                {
                    return false;
                }

                index += op.Length;
                Space();
                break;
            }
            if (Eat('[') && !Sequence(']'))
            {
                return false;
            }

            Space();
            if (!Eat('.'))
            {
                break;
            }

            Space();
        }
        if (Eat('('))
        {
            Space();
            if (!Eat(')') && !Sequence(')'))
            {
                return false;
            }

            Space();
        }
        return true;
    }
}
