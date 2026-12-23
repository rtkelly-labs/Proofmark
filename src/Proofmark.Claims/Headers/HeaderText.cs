namespace Proofmark.Claims.Headers;

/// <summary>The words and symbols of a header's text: names, spaces and punctuation.</summary>
internal static class HeaderText
{
    /// <summary>A C# identifier, or <c>_</c>, at <paramref name="at"/>; null when none starts there.</summary>
    public static string? Identifier(string text, ref int at)
    {
        var start = at;
        while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] == '_') && (at > start || !char.IsDigit(text[at])))
        {
            at++;
        }

        return at > start ? text.Substring(start, at - start) : null;
    }

    /// <summary>Skips the spaces at <paramref name="at"/>.</summary>
    public static void Spaces(string text, ref int at)
    {
        while (at < text.Length && text[at] == ' ')
        {
            at++;
        }
    }

    /// <summary>Takes <paramref name="symbol"/>, after any spaces; whether it was there.</summary>
    public static bool Take(string text, ref int at, char symbol)
    {
        Spaces(text, ref at);
        if (at < text.Length && text[at] == symbol)
        {
            at++;
            Spaces(text, ref at);
            return true;
        }

        return false;
    }
}
