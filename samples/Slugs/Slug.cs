using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Slugs;

/// <summary>URL slugs: lower-case ASCII words joined by single hyphens.</summary>
public static class Slug
{
    /// <summary>The slug for a title: accents dropped, every run of other characters one hyphen, none at the ends.</summary>
    /// <code>
    /// "Hello, World!" -- From() --> "hello-world"
    /// "  Proofmark   0.1  " -- From() --> "proofmark-0-1"
    /// "Crème brûlée" -- From() --> "creme-brulee"
    /// "TITLE" -- From() --> "title"    the same in every culture, Turkish included
    /// "!!!" -- From() --> ""
    /// </code>
    public static string From(string title)
    {
        var text = new StringBuilder(title.Length);
        foreach (var c in title.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            _ = text.Append(char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
        }

        return Hyphens.Replace(text.ToString(), "-").Trim('-');
    }

    /// <summary>Whether a text is already a slug.</summary>
    /// <code>
    /// "hello-world" -- IsSlug() --> true
    /// "Hello-World" -- IsSlug() --> false
    /// "hello--world" -- IsSlug() --> false
    /// "-hello" -- IsSlug() --> false
    /// "" -- IsSlug() --> false
    /// </code>
    public static bool IsSlug(string text) => Shape.IsMatch(text);

    /// <summary>A slug cut to at most <paramref name="max"/> characters, at a hyphen when it can be.</summary>
    /// <code>
    /// "hello-big-world", 9 -- Truncate() --> "hello-big"
    /// "hello-big-world", 11 -- Truncate() --> "hello-big"
    /// "hello", 3 -- Truncate() --> "hel"
    /// "hello", 10 -- Truncate() --> "hello"
    /// </code>
    public static string Truncate(string slug, int max)
    {
        if (slug.Length <= max)
        {
            return slug;
        }

        var cut = slug.LastIndexOf('-', max);
        return cut > 0 ? slug[..cut] : slug[..max];
    }

    private static readonly Regex Hyphens = new("-{2,}", RegexOptions.CultureInvariant);

    private static readonly Regex Shape = new("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant);
}
