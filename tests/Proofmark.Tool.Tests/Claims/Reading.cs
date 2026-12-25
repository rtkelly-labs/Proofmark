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

    [Fact]
    public void A_page_s_claims_fences_are_read_with_their_first_line_and_info()
    {
        var fences = ClaimsFences.Read("a.md", "Text\r\n\r\n```claims refuses PM0520\r\nM:A\r\n```\r\n\r\n```csharp\r\nx\r\n```\r\n```claims\r\nP:B\r\n    1 --> 1\r\n```\r\n");

        Assert.Equal([(4, "claims refuses PM0520", "M:A", "PM0520"), (11, "claims", "P:B\n    1 --> 1", "")], fences.Select(static f => (f.FirstLine, f.Info, f.Text, string.Join(' ', f.Refuses))));
        Assert.Equal(["PM0403", "PM0404"], new ClaimsFence(1, "", "claims refuses PM0403 PM0404", "", null).Refuses);
    }

    [Theory]
    [InlineData("claims fails")]
    [InlineData("claims refuses")]
    [InlineData("claims from x refuses")]
    public void Only_a_refuses_fence_expects_a_code(string info) => Assert.Empty(new ClaimsFence(1, "", info, "", null).Refuses);

    [Fact]
    public void A_fence_whose_first_word_is_not_claims_is_skipped() =>
        Assert.Empty(ClaimsFences.Read("a.md", "```claimsx\nM:A\n```\n```\nM:A\n```\n"));

    [Theory]
    [InlineData("/// ", "a.rs")]
    [InlineData("    ///   ", "a.cpp")]
    [InlineData("//\t", "a.go")]
    [InlineData("     * ", "Shop.java")]
    [InlineData("  #   ", "a.rb")]
    [InlineData("    ", "a.py")]
    [InlineData("", "a.go")]
    [InlineData("> ", "a.md")]
    public void What_stands_before_a_fence_is_the_margin_of_each_line(string margin, string path)
    {
        string[] lines = ["```claims", "A.b", "", "    1 -- b() --> 2", "```"];
        var text = "x\n" + string.Concat(lines.Select(line => (margin + line).TrimEnd() + "\n")) + margin + "after\n";

        var fence = Assert.Single(ClaimsFences.Read(path, text));

        Assert.Equal((3, margin, "A.b\n\n    1 -- b() --> 2", null), (fence.FirstLine, fence.Margin, fence.Text, fence.Unclosed));
    }

    [Theory]
    [InlineData("a.go", "// ```claims\n// A.b\nfunc b() {}\n", "1:4 line 3 does not start as this one does, with '// '")]
    [InlineData("a.py", "    \"\"\"```claims\n    A.b\n    ```\n", "1:8 line 2 does not start as this one does, with '    \"\"\"'")]
    [InlineData("a.js", "/** ```claims\n * A.b\n * ```\n", "1:5 line 2 does not start as this one does, with '/** '")]
    [InlineData("a.md", "```claims\nA.b", "1:1 the file ends first")]
    public void A_fence_that_never_closes_says_where_it_stopped(string path, string text, string why)
    {
        var unclosed = Assert.Single(ClaimsFences.Read(path, text)).Unclosed!;

        Assert.Equal("PM1010", unclosed.Code);
        Assert.StartsWith("this claims block never closes, so its claims are not run: ", unclosed.Message, StringComparison.Ordinal);
        Assert.Contains(why, $"{unclosed.Line}:{unclosed.Column} {unclosed.Message[59..]}", StringComparison.Ordinal);
    }

    [Fact]
    public void A_longer_fence_shows_the_claims_fence_in_it()
    {
        Assert.Empty(ClaimsFences.Read("a.md", "````markdown\n```claims\nA.b\n```\n````\n"));
        _ = Assert.Single(ClaimsFences.Read("a.md", "````\n```claims\nA.b\n```\n"));
    }

    [Theory]
    [InlineData("a.js", "const text = `\n```\n`;\n// ```claims\n// A.b\n// ```\n", 1)]
    [InlineData("a.py", "write(\"```claims\\nA.b\\n```\")\n", 0)]
    [InlineData("a.rs", "/// ```rust\n/// b();\n/// ```\n", 0)]
    public void Backticks_in_source_are_a_fence_only_when_they_open_claims(string path, string text, int fences) =>
        Assert.Equal(fences, ClaimsFences.Read(path, text).Count);
}
