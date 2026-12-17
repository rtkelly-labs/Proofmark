namespace Durations;

/// <summary>What parsing a duration gave: its length in seconds, or where and why it failed.</summary>
public abstract record Parsed
{
    private Parsed()
    {
    }

    /// <summary>A duration, in seconds.</summary>
    public sealed record Seconds(int Value) : Parsed
    {
        /// <inheritdoc/>
        public override string ToString() => $"Seconds({Value})";
    }

    /// <summary>A failure at a column (from 1), with a message that says how to fix it.</summary>
    public sealed record Failed(int Column, string Message) : Parsed
    {
        /// <inheritdoc/>
        public override string ToString() => $"Failed({Column}, \"{Message}\")";
    }
}

/// <summary>Durations written as a person writes them: <c>90s</c>, <c>1m30s</c>, <c>2h</c>.</summary>
public static class Duration
{
    /// <summary>Parses a duration: numbers each followed by a unit (h, m or s), largest unit first, each unit once.</summary>
    /// <code>
    /// "90s" -- Parse() --> Seconds(90)
    /// "1m30s" -- Parse() --> Seconds(90)
    /// "2h" -- Parse() --> Seconds(7200)
    /// "1h1m1s" -- Parse() --> Seconds(3661)
    /// "" -- Parse() --> Failed(1, "expected a number")
    /// "5x" -- Parse() --> Failed(2, "unknown unit 'x'; use h, m or s")
    /// "10" -- Parse() --> Failed(3, "expected a unit after 10; use h, m or s")
    /// "1s1m" -- Parse() --> Failed(4, "'m' can't follow 's'; write the largest unit first")
    /// </code>
    public static Parsed Parse(string text)
    {
        var (total, at, last) = (0, 0, int.MaxValue);
        do
        {
            var start = at;
            while (at < text.Length && char.IsAsciiDigit(text[at]))
            {
                at++;
            }

            if (at == start)
            {
                return new Parsed.Failed(at + 1, "expected a number");
            }

            var number = int.Parse(text.AsSpan(start, at - start), System.Globalization.CultureInfo.InvariantCulture);
            if (at == text.Length)
            {
                return new Parsed.Failed(at + 1, $"expected a unit after {number}; use h, m or s");
            }

            var (unit, size) = text[at] switch
            {
                'h' => (0, 3600),
                'm' => (1, 60),
                's' => (2, 1),
                _ => (-1, 0),
            };
            if (unit < 0)
            {
                return new Parsed.Failed(at + 1, $"unknown unit '{text[at]}'; use h, m or s");
            }

            if (unit <= last && last != int.MaxValue)
            {
                return new Parsed.Failed(at + 1, $"'{text[at]}' can't follow '{"hms"[last]}'; write the largest unit first");
            }

            (total, last, at) = (total + (number * size), unit, at + 1);
        }
        while (at < text.Length);

        return new Parsed.Seconds(total);
    }

    /// <summary>Formats seconds the way <see cref="Parse"/> reads them, largest unit first.</summary>
    /// <code>
    /// 90 -- Format() --> "1m30s"
    /// 7200 -- Format() --> "2h"
    /// 0 -- Format() --> "0s"
    /// </code>
    public static string Format(int seconds)
    {
        var (h, m, s) = (seconds / 3600, seconds / 60 % 60, seconds % 60);
        var text = (h > 0 ? $"{h}h" : "") + (m > 0 ? $"{m}m" : "") + (s > 0 ? $"{s}s" : "");
        return text.Length == 0 ? "0s" : text;
    }
}
