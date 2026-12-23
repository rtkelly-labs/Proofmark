using Proofmark.Generator.DocClaims;
using Xunit;

namespace Proofmark.Generator.Tests;

/// <summary>
/// GeneratorSafety, text half: the doc-text scanner reads any comment text without throwing; what it can't read gives
/// no block rather than an error.
/// </summary>
public sealed class DocTextReading
{
    [Theory]
    [InlineData("x =&gt; x &amp;&amp; y", "x => x && y")]
    [InlineData("&lt;a&gt; &quot;b&quot; &apos;c&apos;", "<a> \"b\" 'c'")]
    [InlineData("a &nbsp; b &", "a &nbsp; b &")]
    [InlineData("plain", "plain")]
    public void The_five_xml_entities_decode_and_nothing_else_does(string raw, string decoded) =>
        Assert.Equal(decoded, DocText.Decode(raw));

    [Theory]
    [InlineData("x =&gt; 1", 0, 0)]
    [InlineData("x =&gt; 1", 3, 3)]
    [InlineData("x =&gt; 1", 5, 8)]
    [InlineData("ab", 5, 5)]
    public void A_decoded_index_maps_to_its_raw_index(string raw, int decoded, int rawIndex) =>
        Assert.Equal(rawIndex, DocText.RawIndex(raw, decoded));

    [Theory]
    [InlineData("<code>a ──▶ b")]
    [InlineData("<code")]
    [InlineData("<codex>a ──▶ b</codex>")]
    [InlineData("<code lang=>a</code>")]
    [InlineData("<code lang=\"x>a</code>")]
    [InlineData("<code lang=x>a</code>")]
    [InlineData("<code lang=xax>a</code>")]
    public void Malformed_blocks_give_no_block_or_no_lang(string text)
    {
        var blocks = DocText.CodeBlocks(DocText.ContentLines("/// " + text));

        Assert.All(blocks, b => Assert.Null(b.Lang));
    }

    [Theory]
    [InlineData("<code xlang=\"a\" lang=\"b\">x</code>", "b")]
    [InlineData("<code xlang=\"a\">x</code>", null)]
    [InlineData("<code\tlang='b' xlang='a'>x</code>", "b")]
    public void The_lang_attribute_is_matched_by_its_whole_name(string text, string? lang) =>
        Assert.Equal(lang, Assert.Single(DocText.CodeBlocks(DocText.ContentLines("/// " + text))).Lang);

    [Fact]
    public void An_unclosed_block_runs_to_the_last_line_and_says_it_never_closes()
    {
        var block = Assert.Single(DocText.CodeBlocks(DocText.ContentLines("/// <code>\n/// a ──▶ b\n")));

        Assert.False(block.Closed);
        Assert.Equal(["", " a ──▶ b", ""], block.Lines.Select(static line => line.Text));
    }

    [Theory]
    [InlineData("<code lang=\"gherkin\">a</code>", "gherkin")]
    [InlineData("<code x=\"a\" lang=\"b\">a</code>", "b")]
    [InlineData("<code langs lang=\"b\">a</code>", "b")]
    public void The_lang_attribute_is_found_by_its_name(string text, string lang) =>
        Assert.Equal(lang, Assert.Single(DocText.CodeBlocks(DocText.ContentLines("/// " + text))).Lang);

    [Fact]
    public void A_block_may_open_and_close_at_the_start_of_a_line()
    {
        var block = Assert.Single(DocText.CodeBlocks([("<code>", 0), ("a", 10), ("</code>", 20)]));
        var oneLine = Assert.Single(DocText.CodeBlocks([("<code>a</code>", 0)]));

        Assert.Equal([("", 6), ("a", 10), ("", 20)], block.Lines);
        Assert.Equal([("a", 6)], oneLine.Lines);
    }

    [Theory]
    [InlineData("/// a\n", " a|3", "|6")]
    [InlineData("\n/// a", "|0", " a|4")]
    public void A_line_break_at_either_end_still_splits_lines(string comment, string first, string second) =>
        Assert.Equal([first, second], DocText.ContentLines(comment).Select(line => $"{line.Text}|{line.Offset}"));

    [Fact]
    public void Content_lines_strip_the_comment_margin_and_keep_offsets() =>
        Assert.Equal(
            [(" a", 3), (" b", 13), ("", 19), (" c", 22), ("plain", 25)],
            DocText.ContentLines("/// a\r\n\t  /// b\n/**\n * c\nplain"));
}
