using System.Text;
using CsCheck;
using Proofmark.Expressions;
using Proofmark.Scenarios;
using Proofmark.Tool.Claims;
using Xunit;

namespace Proofmark.Tool.Tests.Formatting;

/// <summary><c>proofmark format</c>: the canonical layout of a .claims file, its laws, and the command around it.</summary>
public sealed class Format
{
    private const string Header = "M:Lib.Calc.Add(System.Int32,System.Int32)";

    [Fact]
    public void A_claim_reads_with_one_space_round_its_arrows_and_four_before_each_note()
    {
        var formatted = ClaimsFormatter.Format($"{Header}\n\t1 ,  2  --  Add()   -->   3  \n  x ── Add(1) ──▶ 2      given x == 1\n  1,2 -- Add() --> 3      (x  not called)\n");

        Assert.Equal($"{Header}\n    1, 2 -- Add() --> 3\n    x -- Add(1) --> 2    given x == 1\n    1, 2 -- Add() --> 3    (x not called)\n", formatted);
    }

    [Fact]
    public void A_definition_reads_name_equals_value_in_brackets()
    {
        Assert.Equal($"{Header}\n    (two = 1 + 1)\n    two, 1 -- Add() --> 3\n", ClaimsFormatter.Format($"{Header}\n (  two=1 + 1 )\n two, 1 -- Add() --> 3\n"));
    }

    [Fact]
    public void A_line_that_does_not_parse_keeps_its_text_and_only_its_indent_changes()
    {
        var file = $"{Header}\n  2, 3 -- Add( --> 5\n\t2 plus 3 is 5   \n  1,2 --Add()-->3\n";

        Assert.Equal($"{Header}\n    2, 3 -- Add( --> 5\n    2 plus 3 is 5\n    1,2 --Add()-->3\n", ClaimsFormatter.Format(file));
    }

    [Fact]
    public void A_claim_the_printer_cannot_keep_on_one_line_keeps_its_text()
    {
        // The printer refuses only Gherkin's shapes (two outcomes, examples), never a claim read from one line; a refusal
        // keeps the text, as a printer that refuses everything shows.
        Assert.Equal($"{Header}\n    1,  2 -- Add() --> 3\n", ClaimsFormatter.Format($"{Header}\n  1,  2 -- Add() --> 3\n", static _ => ""));
    }

    [Fact]
    public void Using_lines_are_sorted_once_each_within_their_run_and_a_blank_line_comes_before_the_first_header()
    {
        var file = "# imports\nusing  Lib.Inner\nusing Lib\nusing Lib.Inner\n# more\nusing B\nusing A\n" + Header + "\n    1, 2 -- Add() --> 3\n";

        Assert.Equal(
            "# imports\nusing Lib\nusing Lib.Inner\n# more\nusing A\nusing B\n\n" + Header + "\n    1, 2 -- Add() --> 3\n",
            ClaimsFormatter.Format(file));
    }

    [Fact]
    public void Blocks_are_one_blank_line_apart_with_their_margin_comments_and_no_blank_starts_or_ends_the_file()
    {
        var file = $"\n\n{Header}\n    1, 2 -- Add() --> 3\n# the zero\n# of Calc\nP:Lib.Calc.Zero\n\n\n\n    Zero --> 0\n\n# last\n{Header}\n    0, 0 -- Add() --> 0\n\n\n";

        Assert.Equal(
            $"{Header}\n    1, 2 -- Add() --> 3\n\n# the zero\n# of Calc\nP:Lib.Calc.Zero\n    Zero --> 0\n\n# last\n{Header}\n    0, 0 -- Add() --> 0\n",
            ClaimsFormatter.Format(file));
    }

    [Fact]
    public void A_definition_moves_before_its_sections_claims_with_the_comments_directly_above_it()
    {
        var file = $"""
            {Header}
              # the first claim
                two, 1 -- Add() --> 3
                # two, spelled out
                (two = 2)

                three, 1 -- Add() --> 4
                (three = 3)
            # a section of its own: its definition stays below the label
                (four = 4)
                four, 1 -- Add() --> 5
                1, 1 -- Add() --> two
                (five = 5)

            """;

        Assert.Equal(
            $"""
            {Header}
                # two, spelled out
                (two = 2)
                (three = 3)
                # the first claim
                two, 1 -- Add() --> 3

                three, 1 -- Add() --> 4
            # a section of its own: its definition stays below the label
                (four = 4)
                (five = 5)
                four, 1 -- Add() --> 5
                1, 1 -- Add() --> two

            """,
            ClaimsFormatter.Format(file));
    }

    [Fact]
    public void Two_definitions_of_one_name_keep_their_order_so_the_first_still_stands()
    {
        var formatted = ClaimsFormatter.Format($"{Header}\n    two, 1 -- Add() --> 3\n    (two = 2)\n    (two = 3)\n");

        Assert.Equal($"{Header}\n    (two = 2)\n    (two = 3)\n    two, 1 -- Add() --> 3\n", formatted);
    }

    [Fact]
    public void A_file_keeps_its_line_ending_and_an_empty_one_stays_empty()
    {
        Assert.Equal($"{Header}\r\n    1, 2 -- Add() --> 3\r\n", ClaimsFormatter.Format($"{Header}\r\n  1, 2 -- Add() --> 3"));
        Assert.Equal("", ClaimsFormatter.Format(""));
        Assert.Equal("", ClaimsFormatter.Format("\n  \n\t\n"));
    }

    [Fact]
    public void Lines_under_no_member_and_using_lines_after_one_keep_their_text()
    {
        var file = $"  1, 2 -- Add() --> 3\n{Header}\nusing Lib\n    1, 2 -- Add() --> 3\n";

        Assert.Equal($"    1, 2 -- Add() --> 3\n\n{Header}\nusing Lib\n    1, 2 -- Add() --> 3\n", ClaimsFormatter.Format(file));
    }

    [Fact]
    public void Formatting_twice_changes_nothing_the_first_time_did_not() => Files.Sample(static file =>
    {
        var once = ClaimsFormatter.Format(file);
        Assert.Equal(once, ClaimsFormatter.Format(once));
    });

    [Fact]
    public void Formatting_changes_no_claim_definition_comment_or_diagnostic() => Files.Sample(static file =>
        Assert.Equal(Meaning(file), Meaning(ClaimsFormatter.Format(file))));

    [Fact]
    public void Every_real_claims_file_formats_to_the_same_meaning_and_a_second_format_changes_nothing()
    {
        var files = Directory.GetFiles(Path.Combine(Repository, "realpackages"), "*.claims", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        foreach (var path in files)
        {
            var file = File.ReadAllText(path);
            var once = ClaimsFormatter.Format(file);

            Assert.Equal((path, Meaning(file)), (path, Meaning(once)));
            Assert.Equal((path, once), (path, ClaimsFormatter.Format(once)));
        }
    }

    [Fact]
    public async Task Format_rewrites_each_file_not_laid_out_canonically_and_names_it()
    {
        using var tool = new ToolHarness();
        var messy = tool.Write("claims/a.claims", $"{Header}\n  1,2 -- Add() --> 3\n");
        var tidy = tool.Write("claims/b.claims", $"{Header}\n    1, 2 -- Add() --> 3\n");
        var before = File.GetLastWriteTimeUtc(tidy);
        _ = tool.Write("claims/notes.md", "# not a claims file\n");

        var exit = await tool.Run("format", "claims");

        Assert.Equal((0, "claims/a.claims\n1 of 2 files formatted\n"), (exit, tool.Out));
        Assert.Equal($"{Header}\n    1, 2 -- Add() --> 3\n", await File.ReadAllTextAsync(messy, TestContext.Current.CancellationToken));
        Assert.Equal(before, File.GetLastWriteTimeUtc(tidy));
    }

    [Fact]
    public async Task Check_changes_nothing_and_exits_1_when_a_file_is_not_laid_out_canonically()
    {
        using var tool = new ToolHarness();
        var messy = tool.Write("a.claims", $"{Header}\n  1,2 -- Add() --> 3\n");

        var exit = await tool.Run("format", "a.claims", "--check");

        Assert.Equal((1, "a.claims\n1 of 1 file not laid out canonically\n"), (exit, tool.Out));
        Assert.Equal($"{Header}\n  1,2 -- Add() --> 3\n", await File.ReadAllTextAsync(messy, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Check_exits_0_when_every_file_is_laid_out_canonically()
    {
        using var tool = new ToolHarness();
        _ = tool.Write("a.claims", $"{Header}\n    1, 2 -- Add() --> 3\n");

        Assert.Equal((0, "0 of 1 file not laid out canonically\n"), (await tool.Run("format", "--check", "a.claims"), tool.Out));
    }

    [Fact]
    public async Task A_byte_order_mark_is_kept()
    {
        using var tool = new ToolHarness();
        var path = Path.Combine(tool.Root, "a.claims");
        await File.WriteAllBytesAsync(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes($"{Header}\n  1, 2 -- Add() --> 3\n")], TestContext.Current.CancellationToken);

        Assert.Equal(0, await tool.Run("format", "a.claims"));

        Assert.Equal([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes($"{Header}\n    1, 2 -- Add() --> 3\n")], await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("name at least one path")]
    [InlineData("notes.md is no .claims file", "notes.md")]
    [InlineData("missing is no file or directory", "missing")]
    [InlineData("'--write' is no option of this command", "a.claims", "--write")]
    [InlineData("'-p:X=1' is no option of this command", "a.claims", "-p:X=1")]
    public async Task A_usage_error_exits_2_with_the_help(string error, params string[] args)
    {
        using var tool = new ToolHarness();
        _ = tool.Write("a.claims", Header + "\n");
        _ = tool.Write("notes.md", "# notes\n");

        Assert.Equal(2, await tool.Run(["format", .. args]));
        Assert.StartsWith($"proofmark: {error}\n\nproofmark format <paths>", tool.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_pages_example_formats_to_its_tidy_form()
    {
        var layout = Path.Combine(AppContext.BaseDirectory, "Docs", "examples", "layout");

        Assert.Equal(File.ReadAllText(Path.Combine(layout, "tidy.claims")), ClaimsFormatter.Format(File.ReadAllText(Path.Combine(layout, "messy.claims"))));
    }

    private static string Repository
    {
        get
        {
            var directory = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(directory, "Proofmark.slnx")))
            {
                directory = Path.GetDirectoryName(directory)!;
            }

            return directory;
        }
    }

    /// <summary>What a file says, whatever its layout: its using lines, and each block's header, definitions (in order),
    /// claims (in order, as printed), comments, and the codes a parse gives.</summary>
    private static string Meaning(string file)
    {
        var text = ClaimsText.Read(file);
        var meaning = new StringBuilder();
        _ = meaning.AppendJoin(" | ", text.Preamble.Where(static line => line.Kind == ClaimsLineKind.Using).Select(static line => string.Join(' ', line.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))).Distinct().Order(StringComparer.Ordinal)).Append('\n');
        _ = meaning.AppendJoin(" | ", text.Preamble.Where(static line => line.Kind is not (ClaimsLineKind.Using or ClaimsLineKind.Blank)).Select(Piece)).Append('\n');
        foreach (var block in text.Blocks)
        {
            _ = meaning.Append(block.Header.Text).Append('\n')
                .AppendJoin(" | ", block.Lines.Where(IsDefinition).Select(Piece)).Append('\n')
                .AppendJoin(" | ", block.Lines.Where(static line => line.Kind is not (ClaimsLineKind.Comment or ClaimsLineKind.Blank) && !IsDefinition(line)).Select(Piece)).Append('\n')
                .AppendJoin(" | ", block.Lines.Where(static line => line.Kind == ClaimsLineKind.Comment).Select(static line => line.Text).Order(StringComparer.Ordinal)).Append('\n');
        }

        var codes = SyntaxCheck.Check("a.claims", file, 1, bound: false).Select(static diagnostic => diagnostic.Code).Order(StringComparer.Ordinal);
        return meaning.AppendJoin(' ', codes).ToString();
    }

    private static bool IsDefinition(ClaimsLine line) => line.Kind == ClaimsLineKind.Body && ClaimParser.ParseLine(line.Text, new Position(1, 1)) is { Line: ClaimDefinition, Diagnostics.Count: 0 };

    private static string Piece(ClaimsLine line) => ClaimParser.ParseLine(line.Text, new Position(1, 1)) switch
    {
        { Diagnostics.Count: 0, Line: Claim claim } when ClaimPrinter.TryPrintLine(claim, out var printed) => printed,
        { Diagnostics.Count: 0, Line: ClaimDefinition definition } => $"{definition.Name.Text} = {definition.Value.Text}",
        _ => line.Text,
    };

    private static Gen<string> Pick(params string[] choices) => Gen.OneOf(choices.Select(Gen.Const).ToArray());

    /// <summary>A line of a claims file, any of its kinds, at any indent and with any trailing white space.</summary>
    private static readonly Gen<string> Line = Gen.Select(
        Gen.Frequency(
            (2, Pick(Header, "P:Lib.Calc.Zero", "T:Lib.Calc", "Z")),
            (1, Pick("using Lib", "using  Lib.Inner", "using System")),
            (2, Pick("# a test", "# note: (two = 2)")),
            (6, Pick("1, 2 -- Add() --> 3", "1,2 --Add()-->3", "1, 2 ── Add() ──▶ 3", "x -- Add(1) --> 2      given x == 1", "two, 1 -- Add() --> 3    (Add not called)", "1 -- Add( --> 5", "2 plus 3 is 5", "1 ,  2  --  Add()   -->   3", "1, 2 -- Add() --> 3      (x  not called)")),
            (4, Pick("(two = 2)", "( two=2 )", "(three = 1 + 2)", "(two = 3)", "(x=1)", "(bad = 1 +)")),
            (2, Pick("", " "))),
        Pick("", "", "  ", "    ", "\t", "      "),
        Pick("", "", " ", "\t"),
        static (text, indent, trailing) => text.Length == 0 ? trailing : indent + text + trailing);

    /// <summary>A messy claims file: any lines, either line ending, with or without a final one.</summary>
    private static readonly Gen<string> Files = Gen.Select(Line.Array[0, 14], Pick("\n", "\r\n"), Gen.Bool,
        static (lines, newline, final) => string.Join(newline, lines) + (final && lines.Length > 0 ? newline : ""));
}
