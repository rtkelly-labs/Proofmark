using System.Text;
using Proofmark.Scenarios;

namespace Proofmark.Generator.DocClaims;

/// <summary>
/// Finds <c>&lt;code&gt;</c> blocks in the text of a doc comment and decodes their XML entities. It works on the
/// comment's text, not the compiler's parsed XML, so it reads the same whatever the project's documentation mode,
/// and it never throws: text it can't read yields no block.
/// </summary>
internal static class DocText
{
    /// <summary>
    /// The outcome arrow's spellings as a decoded line holds them; a block without one holds no claims. A doc comment's
    /// raw text may also escape the ASCII one (<see cref="ClaimArrows.EscapedOutcome"/>).
    /// </summary>
    public static readonly string[] Arrows = [ClaimArrows.Outcome, ClaimArrows.UnicodeOutcome];

    /// <summary>The outcome arrow's spellings in a doc comment's raw text, for the syntactic filter.</summary>
    public static readonly string[] RawArrows = [ClaimArrows.Outcome, ClaimArrows.EscapedOutcome, ClaimArrows.UnicodeOutcome];

    /// <summary>The <c>lang</c> of a Gherkin scenario block, which is read whether or not it has an arrow.</summary>
    public const string Gherkin = "gherkin";

    /// <summary>
    /// The <c>lang</c> that marks a block of claim lines explicitly. A block with no <c>lang</c> holds claims too; one with
    /// any other <c>lang</c> (<c>csharp</c>, <c>mermaid</c>) is never read as claims, whatever arrows it shows.
    /// </summary>
    public const string Claims = "claims";

    /// <summary>A Gherkin block's <c>lang</c> attribute in double quotes; the syntactic filter looks for it.</summary>
    public const string GherkinTag = "lang=\"gherkin\"";

    /// <summary>The same attribute in single quotes, which <see cref="CodeBlocks"/> reads as well.</summary>
    public const string GherkinTagSingleQuoted = "lang='gherkin'";

    private static readonly (string Entity, char Value)[] Entities =
        [("&lt;", '<'), ("&gt;", '>'), ("&amp;", '&'), ("&quot;", '"'), ("&apos;", '\'')];

    // A content line's margin: a doc line's slashes, or a block comment's opening, closing or star.
    private static readonly string[] Prefixes = ["///", "/**", "*/", "*"];

    /// <summary>
    /// The comment's content lines: each line's text after <c>///</c> (or a <c>/** … */</c> margin), with its offset in
    /// <paramref name="comment"/>.
    /// <code>
    /// "/// a\n    /// b" ──▶ [(" a", 3), (" b", 14)]
    /// </code>
    /// </summary>
    public static List<(string Text, int Offset)> ContentLines(string comment)
    {
        var lines = new List<(string, int)>();
        var start = 0;
        while (start <= comment.Length)
        {
            var end = comment.IndexOf('\n', start);
            end = end < 0 ? comment.Length : end;
            var lineEnd = end;
            while (lineEnd > start && comment[lineEnd - 1] == '\r')
            {
                lineEnd--;
            }

            var at = start;
            while (at < lineEnd && comment[at] is ' ' or '\t')
            {
                at++;
            }

            at += Prefix(comment, at, lineEnd);
            lines.Add((comment.Substring(at, lineEnd - at), at));
            start = end + 1;
        }

        return lines;
    }

    private static int Prefix(string comment, int at, int lineEnd)
    {
        foreach (var prefix in Prefixes)
        {
            if (lineEnd - at >= prefix.Length && string.CompareOrdinal(comment, at, prefix, 0, prefix.Length) == 0)
            {
                return prefix.Length;
            }
        }

        return 0;
    }

    /// <summary>
    /// The <c>&lt;code&gt;</c> blocks among <paramref name="lines"/>: for each, its <c>lang</c> attribute and its inner
    /// lines with their offsets, and whether it closes. A block that never closes runs to the last line.
    /// <code>
    /// ["&lt;code&gt;", "a ──▶ b", "&lt;/code&gt;"]           ──▶ [(null, ["a ──▶ b"], true)]
    /// ["&lt;code lang=\"gherkin\"&gt;", "Given x", "&lt;/code&gt;"] ──▶ [("gherkin", ["Given x"], true)]
    /// ["&lt;code&gt;a ──▶ b&lt;/code&gt;"]                   ──▶ [(null, ["a ──▶ b"], true)]
    /// ["&lt;code&gt;", "a ──▶ b"]                         ──▶ [(null, ["a ──▶ b"], false)]
    /// </code>
    /// </summary>
    public static List<(string? Lang, List<(string Text, int Offset)> Lines, bool Closed)> CodeBlocks(List<(string Text, int Offset)> lines)
    {
        var blocks = new List<(string?, List<(string, int)>, bool)>();
        string? lang = null;
        List<(string, int)>? open = null;
        foreach (var (text, offset) in lines)
        {
            var from = 0;
            while (true)
            {
                if (open is null)
                {
                    var tag = text.IndexOf("<code", from, System.StringComparison.Ordinal);
                    var close = tag < 0 ? -1 : text.IndexOf('>', tag);
                    // Stryker disable once Equality : a found tag puts '>' after it, so close is never 0
                    if (close < 0 || !IsCodeTag(text, tag, close))
                    {
                        break;
                    }

                    lang = Attribute(text.Substring(tag, close - tag), "lang");
                    open = [];
                    from = close + 1;
                }
                else
                {
                    var end = text.IndexOf("</code>", from, System.StringComparison.Ordinal);
                    open.Add((text.Substring(from, (end < 0 ? text.Length : end) - from), offset + from));
                    if (end < 0)
                    {
                        break;
                    }

                    blocks.Add((lang, open, true));
                    open = null;
                    // Stryker disable once String : skipping no characters finds the same next tag, since "</code>" holds no "<code"
                    from = end + "</code>".Length;
                }
            }
        }

        if (open is not null)
        {
            blocks.Add((lang, open, false));
        }

        return blocks;
    }

    // <code>, <code lang="x">, but not <codeblock>.
    private static bool IsCodeTag(string text, int tag, int close) =>
        close == tag + "<code".Length || text[tag + "<code".Length] is ' ' or '\t';

    private static string? Attribute(string tag, string name)
    {
        // The name must start an attribute, so lang= inside xlang= doesn't match; the tag starts with <code, so a
        // match is never at 0.
        var at = tag.IndexOf(name + "=", System.StringComparison.Ordinal);
        while (at > 0 && tag[at - 1] is not (' ' or '\t'))
        {
            at = tag.IndexOf(name + "=", at + 1, System.StringComparison.Ordinal);
        }

        if (at < 0 || at + name.Length + 1 >= tag.Length)
        {
            return null;
        }

        var quote = tag[at + name.Length + 1];
        var end = quote is '"' or '\'' ? tag.IndexOf(quote, at + name.Length + 2) : -1;
        // Stryker disable once Equality : the closing quote is searched for after the opening one, so it is never at 0
        return end < 0 ? null : tag.Substring(at + name.Length + 2, end - at - name.Length - 2);
    }

    /// <summary>
    /// <paramref name="raw"/> with the five XML entities decoded. Anything else, even a malformed entity, stays as written.
    /// <code>
    /// "x =&amp;gt; x &amp;amp;&amp;amp; y" ──▶ "x => x &amp;&amp; y"
    /// "a &amp;nbsp; b"           ──▶ "a &amp;nbsp; b"
    /// </code>
    /// </summary>
    public static string Decode(string raw)
    {
        // Stryker disable once Block : the fast path only saves work; decoding text with no '&' gives it back unchanged
        if (raw.IndexOf('&') < 0)
        {
            return raw;
        }

        var text = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i += EntityLength(raw, i))
        {
            _ = text.Append(EntityAt(raw, i) is { } e ? e.Value : raw[i]);
        }

        return text.ToString();
    }

    /// <summary>
    /// The index in <paramref name="raw"/> of the character at <paramref name="decodedIndex"/> in its decoded text; an
    /// index past the end maps past the end.
    /// <code>
    /// ("x =&amp;gt; 1", 5) ──▶ 8
    /// </code>
    /// </summary>
    public static int RawIndex(string raw, int decodedIndex)
    {
        var (i, d) = (0, 0);
        for (; d < decodedIndex && i < raw.Length; d++)
        {
            i += EntityLength(raw, i);
        }

        return i + (decodedIndex - d);
    }

    private static int EntityLength(string raw, int at) => EntityAt(raw, at) is { } e ? e.Entity.Length : 1;

    private static (string Entity, char Value)? EntityAt(string raw, int at)
    {
        // Stryker disable once Block : the fast path only saves work; every entity starts with '&'
        if (raw[at] != '&')
        {
            return null;
        }

        foreach (var entity in Entities)
        {
            if (string.CompareOrdinal(raw, at, entity.Entity, 0, entity.Entity.Length) == 0)
            {
                return entity;
            }
        }

        return null;
    }
}
