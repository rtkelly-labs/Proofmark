using CsCheck;
using Xunit;

namespace Proofmark.Hosting.Tests;

/// <summary>
/// A fragment position maps to the document position its character came from, so diagnostics point at the original
/// file. The writer builds text and map together, so they can't disagree.
/// </summary>
public sealed class SourceMaps
{
    // add.yaml, as the toy host sees it:
    //   1  add:
    //   2    - "\"a\" ── add ──▶ 3"
    //   3    - |
    //   4      Scenario: adds
    //   5
    //   6        When add(1, 2)
    private static HostedFragment Quoted() =>
        new FragmentWriter("add.yaml", new DocumentPosition(2, 5))
            .Write("\"", new DocumentPosition(2, 6))
            .Write("a", new DocumentPosition(2, 8))
            .Write("\"", new DocumentPosition(2, 9))
            .Write(" ── add ──▶ 3", new DocumentPosition(2, 11))
            .ToFragment(FragmentKind.Claims, "add");

    private static HostedFragment Block() =>
        new FragmentWriter("add.yaml", new DocumentPosition(3, 5))
            .Write("Scenario: adds", new DocumentPosition(4, 5))
            .NewLine()
            .NewLine()
            .Write("  When add(1, 2)", new DocumentPosition(6, 5))
            .ToFragment(FragmentKind.Gherkin, "add");

    [Theory]
    [InlineData(1, 1, "add.yaml:2:6")]   // an escape maps to its backslash
    [InlineData(1, 2, "add.yaml:2:8")]   // the character after an escape maps past it
    [InlineData(1, 3, "add.yaml:2:9")]
    [InlineData(1, 5, "add.yaml:2:12")]  // inside a run, one for one
    [InlineData(1, 30, "add.yaml:2:37")] // past the line's end, continuing from its last run
    [InlineData(0, -4, "add.yaml:2:6")]  // positions below 1 count as 1
    public void A_quoted_claim_maps_each_character_to_where_it_was_written(int line, int column, string expected) =>
        Assert.Equal(expected, Quoted().Locate(line, column).ToString());

    [Theory]
    [InlineData(1, 1, "add.yaml:4:5")]  // the block's indentation is taken off
    [InlineData(3, 3, "add.yaml:6:7")]  // the fragment skips the blank line, the map doesn't
    [InlineData(2, 1, "add.yaml:4:19")] // a blank line maps just after the text before it
    [InlineData(9, 1, "add.yaml:6:21")] // so does a line past the end
    public void A_block_maps_its_lines_to_the_document_lines_they_came_from(int line, int column, string expected) =>
        Assert.Equal(expected, Block().Locate(line, column).ToString());

    [Fact]
    public void An_empty_fragment_maps_to_its_anchor()
    {
        var fragment = new FragmentWriter("add.yaml", new DocumentPosition(3, 5)).Write("", new DocumentPosition(9, 9)).ToFragment(FragmentKind.Gherkin);

        Assert.Equal(("", "add.yaml:3:5"), (fragment.Text, fragment.Locate(1, 1).ToString()));
    }

    [Fact]
    public void A_fragment_holds_its_text_kind_and_subject()
    {
        var (quoted, block) = (Quoted(), Block());

        Assert.Equal(
            [(FragmentKind.Claims, "add", "\"a\" ── add ──▶ 3"), (FragmentKind.Gherkin, "add", "Scenario: adds\n\n  When add(1, 2)")],
            new[] { (quoted.Kind, quoted.Subject, quoted.Text), (block.Kind, block.Subject, block.Text) });
    }

    [Fact]
    public void Positions_and_locations_print_as_diagnostics_name_them() =>
        Assert.Equal(
            ("3:5", "add.yaml:3:5", "add.yaml", new DocumentPosition(2, 5)),
            (new DocumentPosition(3, 5).ToString(), new SourceLocation("add.yaml", 3, 5).ToString(), Quoted().Map.Path, Quoted().Map.Anchor));

    [Fact]
    public void A_run_is_one_line()
    {
        var writer = new FragmentWriter("add.yaml", new DocumentPosition(1, 1));

        foreach (var run in new[] { "a\nb", "\nb", "\rb", "a\r" })
        {
            var error = Assert.Throws<ArgumentException>(() => writer.Write(run, new DocumentPosition(1, 1)));
            Assert.Equal("A run is one line; write each line break with NewLine(). (Parameter 'text')", error.Message);
        }

        Assert.Equal("text", Assert.Throws<ArgumentNullException>(() => writer.Write(null!, new DocumentPosition(1, 1))).ParamName);
    }

    [Fact]
    public void Maps_are_equal_when_they_were_written_alike()
    {
        Assert.Equal(Quoted(), Quoted());
        Assert.Equal(Quoted().GetHashCode(), Quoted().GetHashCode());
        Assert.True(Quoted().Map.Equals((object)Quoted().Map));
        Assert.False(Quoted().Map.Equals(null));
        Assert.NotEqual(Quoted().Map, Block().Map);
        Assert.NotEqual(Quoted().Map, Rewritten(path: "other.yaml"));
        Assert.NotEqual(Quoted().Map, Rewritten(anchor: new DocumentPosition(9, 9)));
        Assert.NotEqual(Quoted().Map, Rewritten(at: new DocumentPosition(2, 7)));

        static SourceMap Rewritten(string path = "add.yaml", DocumentPosition? anchor = null, DocumentPosition? at = null) =>
            new FragmentWriter(path, anchor ?? new DocumentPosition(2, 5))
                .Write("\"", at ?? new DocumentPosition(2, 6))
                .Write("a", new DocumentPosition(2, 8))
                .Write("\"", new DocumentPosition(2, 9))
                .Write(" ── add ──▶ 3", new DocumentPosition(2, 11))
                .ToFragment(FragmentKind.Claims, "add")
                .Map;
    }

    /// <summary>
    /// The law: when a host copies document text in runs (indentation taken off, cut anywhere), every fragment
    /// character maps to a document position holding the same character.
    /// </summary>
    [Fact]
    public void Every_copied_character_maps_to_the_same_character_in_the_document() =>
        Gen.Select(
                Gen.Int[0, 6],
                Gen.Int[1, 5],
                Gen.String[Gen.Char["ab ─▶(),\t"], 0, 12].Array[1, 6])
            .Sample(static (indent, runLength, lines) =>
            {
                var margin = new string(' ', indent);
                var document = new HostDocument("law.yaml", string.Join('\n', lines.Select(l => margin + l)));
                var writer = new FragmentWriter("law.yaml", new DocumentPosition(1, 1));
                for (var line = 0; line < lines.Length; line++)
                {
                    if (line > 0)
                    {
                        _ = writer.NewLine();
                    }

                    for (var start = 0; start < lines[line].Length; start += runLength)
                    {
                        var run = lines[line].Substring(start, Math.Min(runLength, lines[line].Length - start));
                        _ = writer.Write(run, new DocumentPosition(line + 1, indent + start + 1));
                    }
                }

                var fragment = writer.ToFragment(FragmentKind.Claims);
                var fragmentLines = fragment.Text.Split('\n');
                return fragmentLines.Select((text, l) => text.Select((c, col) =>
                    {
                        var at = fragment.Locate(l + 1, col + 1);
                        return document.Line(at.Line)![at.Column - 1] == c;
                    }).All(static same => same)).All(static same => same);
            });
}
