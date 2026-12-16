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
    public void An_unclosed_block_is_dropped() =>
        Assert.Empty(DocText.CodeBlocks(DocText.ContentLines("/// <code>\n/// a ──▶ b\n")));

    [Fact]
    public void Content_lines_strip_the_comment_margin_and_keep_offsets() =>
        Assert.Equal(
            [(" a", 3), (" b", 13), ("", 19), (" c", 22), ("plain", 25)],
            DocText.ContentLines("/// a\r\n\t  /// b\n/**\n * c\nplain"));
}
