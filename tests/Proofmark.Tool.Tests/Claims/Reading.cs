using Proofmark.Tool.Claims;
using Xunit;

namespace Proofmark.Tool.Tests.Claims;

/// <summary>A <c>.claims</c> file split into lines and blocks, and the claims fences of a Markdown page.</summary>
public sealed class Reading
{
    [Fact]
    public void Each_line_is_sorted_by_its_first_character_and_blocks_run_from_header_to_header()
    {
        var file = ClaimsText.Read("""
            # about
            using NodaTime
                stray --> 1

            M:A.B
            # test T.cs:1
                1 -- F() --> 2
              (x = 1)
            using Late
            P:A.C
            """);

        Assert.Equal(
            [ClaimsLineKind.Comment, ClaimsLineKind.Using, ClaimsLineKind.Body, ClaimsLineKind.Blank, ClaimsLineKind.Header, ClaimsLineKind.Comment, ClaimsLineKind.Body, ClaimsLineKind.Body, ClaimsLineKind.Using, ClaimsLineKind.Header],
            file.Lines.Select(static line => line.Kind));
        Assert.Equal([1, 2, 3, 4], file.Preamble.Select(static line => line.Number));
        Assert.Equal(["M:A.B", "P:A.C"], file.Blocks.Select(static block => block.Header.Text));
        Assert.Equal(["1 -- F() --> 2", "(x = 1)"], file.Blocks[0].Body.Select(static line => line.Text));
        Assert.Equal((5, true), (file.Blocks[0].Body.First().Column, file.Blocks[0].Body.First().Indented));
        Assert.Equal((3, false), (file.Blocks[0].Body.Last().Column, file.Lines[0].Indented));
        Assert.Empty(file.Blocks[1].Lines);
        Assert.Equal("\n", file.Newline);
    }

    [Theory]
    [InlineData("M:A.B\r\n    1 --> 1\r\n", "\r\n", 2)]
    [InlineData("M:A.B\n", "\n", 1)]
    [InlineData("M:A.B", "\n", 1)]
    [InlineData("", "\n", 0)]
    public void The_newline_is_the_first_line_s_and_a_final_newline_ends_the_last_line(string text, string newline, int lines)
    {
        var file = ClaimsText.Read(text);

        Assert.Equal((newline, lines), (file.Newline, file.Lines.Count));
        Assert.All(file.Lines, static line => Assert.DoesNotContain('\r', line.Text));
    }

    [Fact]
    public void A_file_with_no_header_has_only_a_preamble()
    {
        var file = ClaimsText.Read("# only\n");

        Assert.Empty(file.Blocks);
        _ = Assert.Single(file.Preamble);
    }
}
