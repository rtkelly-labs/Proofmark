namespace Proofmark.Scenarios.Common;

/// <summary>String helpers that build the same on netstandard2.0 and .NET.</summary>
internal static class Strings
{
    /// <summary>At most 60 characters of the input, so a message can't be flooded.</summary>
    public static string Quote(string text) => text.Length <= 60 ? text : $"{text.Substring(0, 60)}…";

    /// <summary>Whether <paramref name="text"/> holds <paramref name="word"/>, compared ordinally.</summary>
    public static bool Contains(string text, string word)
    {
        for (var i = 0; i + word.Length <= text.Length; i++)
        {
            if (string.CompareOrdinal(text, i, word, 0, word.Length) == 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Replaces every ordinal occurrence of <paramref name="from"/> with <paramref name="to"/>.</summary>
    public static string Replace(string text, string from, string to)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            if (string.CompareOrdinal(text, i, from, 0, from.Length) == 0)
            {
                builder.Append(to);
                i += from.Length;
            }
            else
            {
                builder.Append(text[i]);
                i++;
            }
        }

        return builder.ToString();
    }
}
