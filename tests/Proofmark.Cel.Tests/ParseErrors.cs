using System.Globalization;
using CsCheck;
using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>The parser's failure catalogue, exact text. The parser never throws: bad input is a diagnostic.</summary>
public sealed class ParseErrors
{
    /// <summary>Pieces of lexically tricky text: digits of every Unicode kind, number and string syntax, any character.</summary>
    private static readonly Gen<string> Fragments = Gen.OneOf(
        Any("0", "7", "\u0661", "\u0662", "\u06F3", "\u0966", "\uFF11", "\u2167", "\u00B2", "\U0001D7D8"),
        Any(".", "e", "E", "+", "-", "x", "0x", "u", "_", "a", " ", "\n", "//", "=", "()", "a:", "x =>", "() =>", "f(", ".all("),
        Any("'", "\"", "'''", "r'", "b'", "\\", "\\u", "\\x", "\uD800", "\uDC00", "(", ")", "[", "]", "{", "}", "=>", ",", ":", "?"),
        Gen.Char.Select(static c => c.ToString()));

    private static Gen<string> Any(params string[] pieces) => Gen.OneOf(pieces.Select(Gen.Const).ToArray());

    [Fact]
    public void The_parser_never_throws_on_any_text() => Fragments.Array[0, 12].Select(string.Concat).Sample(
        static text =>
        {
            Assert.Equal(TokenKind.End, Lexer.Tokenize(new Source(text)).Tokens[^1].Kind);
            foreach (var diagnostic in Parser.Parse(text).Diagnostics.Concat(Spec.ParseDefinitionValue(new Source(text)).Diagnostics))
            {
                Assert.NotEmpty(diagnostic.Render());
            }
        },
        iter: 5000);

    [Theory]
    [InlineData("1 +", "PM0103 expected a value after '+', but the expression ended")]
    [InlineData("1 + )", "PM0103 expected a value after '+', but found ')'")]
    [InlineData("", "PM0103 expected a value, but the expression ended")]
    [InlineData(")", "PM0103 expected a value, but found ')'")]
    [InlineData("(1 + 2", "PM0104 '(' at 1:1 is never closed; expected ')'")]
    [InlineData("[1, 2", "PM0104 '[' at 1:1 is never closed; expected ']'")]
    [InlineData("{'a': 1", "PM0104 '{' at 1:1 is never closed; expected '}'")]
    [InlineData("f(1", "PM0104 '(' at 1:2 is never closed; expected ')'")]
    [InlineData("a[1", "PM0104 '[' at 1:2 is never closed; expected ']'")]
    [InlineData("(1 2)", "PM0105 expected ')', but found '2'")]
    [InlineData("[1 2]", "PM0105 expected ',' or ']', but found '2'")]
    [InlineData("a[1 2]", "PM0105 expected ']', but found '2'")]
    [InlineData("{'a' 1}", "PM0105 expected ':' after the map key, but found '1'")]
    [InlineData("a b", "PM0105 expected the end of the expression, but found 'b'")]
    [InlineData("a ? b", "PM0105 expected ':' after the '?' at 1:3, but the expression ended")]
    [InlineData("1 => 2", "PM0105 expected the end of the expression, but found '=>'")]
    [InlineData("a = 1", "PM0110 Proofmark has no assignment; did you mean '=='?")]
    [InlineData("= 1", "PM0110 Proofmark has no assignment; did you mean '=='?")]
    [InlineData("for x in xs", "PM0111 'for' is reserved: Proofmark has no loops; use all(), exists(), map() or filter()")]
    [InlineData("while", "PM0111 'while' is reserved: Proofmark has no loops; use all(), exists(), map() or filter()")]
    [InlineData("if", "PM0108 'if' is reserved and can't be a name; for a choice write c ? a : b")]
    [InlineData("a if b", "PM0108 'if' is reserved and can't be a name; for a choice write c ? a : b")]
    [InlineData("var", "PM0108 'var' is reserved and can't be a name")]
    [InlineData("loop", "PM0111 'loop' is reserved: Proofmark has no loops; use all(), exists(), map() or filter()")]
    [InlineData("break", "PM0111 'break' is reserved: Proofmark has no loops; use all(), exists(), map() or filter()")]
    [InlineData("continue", "PM0111 'continue' is reserved: Proofmark has no loops; use all(), exists(), map() or filter()")]
    [InlineData("else", "PM0108 'else' is reserved and can't be a name; for a choice write c ? a : b")]
    [InlineData("a & b", "PM0101 '&' isn't an operator; did you mean '&&'?")]
    [InlineData("a | b", "PM0101 '|' isn't an operator; did you mean '||'?")]
    [InlineData("# note", "PM0101 '#' can't start a comment; comments start with //")]
    [InlineData("1 + @", "PM0101 '@' can't appear in an expression")]
    [InlineData("a ── b", "PM0101 '─' can't appear in an expression")]
    [InlineData("1e\u07C6", "PM0105 expected the end of the expression, but found 'e'")]
    [InlineData("\u0661", "PM0101 '\u0661' can't appear in an expression")]
    [InlineData("1.5e+\u0663", "PM0105 expected the end of the expression, but found 'e'")]
    [InlineData("x\u0661", "PM0101 '\u0661' can't appear in an expression")]
    [InlineData("a.+", "PM0112 expected a field name after '.', but found '+'")]
    [InlineData("a.1", "PM0105 expected the end of the expression, but found '.1'")]
    [InlineData("f(x => y => x)", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    [InlineData("a.", "PM0112 expected a field name after '.', but the expression ended")]
    [InlineData("a.?1", "PM0112 expected a field name after '.', but found '1'")]
    [InlineData("a.true", "PM0112 expected a field name after '.', but found 'true'")]
    [InlineData("Msg{a: 1}", "PM0113 Proofmark has no message construction; write a map, as in {\"name\": value}")]
    [InlineData(".", "PM0114 expected a name after a leading '.', as in .a, but the expression ended")]
    [InlineData(". + 1", "PM0114 expected a name after a leading '.', as in .a, but found '+'")]
    [InlineData(".Msg{a: 1}", "PM0113 Proofmark has no message construction; write a map, as in {\"name\": value}")]
    [InlineData("x => x", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    [InlineData("(a, b) => a", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    [InlineData("() => Ok", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    [InlineData("[x => x]", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    [InlineData("f((a, a) => a)", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    [InlineData("f(() => Ok)", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    [InlineData("1 + (x => x)", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    [InlineData("f(a: 1)", "PM0409 named arguments aren't CEL; pass 'a' by position")]
    [InlineData("NewPet(\"Rex\", age: 3)", "PM0409 named arguments aren't CEL; pass 'age' by position")]
    [InlineData("f(a: 1, 2)", "PM0409 named arguments aren't CEL; pass 'a' by position")]
    [InlineData("xs.all(x, by: x)", "PM0409 named arguments aren't CEL; pass 'by' by position")]
    [InlineData("xs.all(x)", "PM0401 all() takes a variable name and a condition, as in xs.all(x, x > 0), or two names and a condition, as in m.all(k, v, v > 0)")]
    [InlineData("xs.exists(1, true)", "PM0401 exists() takes a variable name and a condition, as in xs.exists(x, x > 0), or two names and a condition, as in m.exists(k, v, v > 0)")]
    [InlineData("xs.exists_one(x, a, b)", "PM0401 exists_one() takes a variable name and a condition, as in xs.exists_one(x, x > 0)")]
    [InlineData("xs.map(x => x * 2)", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    [InlineData("m.existsOne(k, v)", "PM0401 existsOne() takes two variable names and a condition, as in m.existsOne(k, v, v > 0)")]
    [InlineData("xs.transformList(i, 1, i)", "PM0401 transformList() takes two variable names and a transform, as in xs.transformList(i, x, x * i), or two names, a filter and a transform")]
    [InlineData("m.transformMap(k, v, a, b, c)", "PM0401 transformMap() takes two variable names and a transform, as in xs.transformMap(i, x, x * i), or two names, a filter and a transform")]
    [InlineData("[1].all(.x, true)", "PM0401 all() takes a variable name and a condition, as in xs.all(x, x > 0), or two names and a condition, as in m.all(k, v, v > 0)")]
    [InlineData("[1].transformList(i, .x, x)", "PM0401 transformList() takes two variable names and a transform, as in xs.transformList(i, x, x * i), or two names, a filter and a transform")]
    [InlineData("m.all(k, k, true)", "PM0411 all() names 'k' twice; give each variable its own name")]
    [InlineData("xs.filter(x)", "PM0401 filter() takes a variable name and a condition, as in xs.filter(x, x > 0)")]
    [InlineData("has(a)", "PM0402 has() takes a field selection, as in has(order.discount)")]
    [InlineData("has(a.b, c)", "PM0402 has() takes a field selection, as in has(order.discount)")]
    [InlineData("has(has(a.b))", "PM0402 has() takes a field selection, as in has(order.discount)")]
    public void Refuses_with_exact_text(string expression, string diagnostic) => Scenario.Refused(expression, diagnostic);

    [Fact]
    public void A_rendered_diagnostic_shows_the_line_and_a_caret()
        => Assert.Equal(
            "error PM0103 at 1:4\n1 +\n   ^ expected a value after '+', but the expression ended",
            Parser.Parse("1 +").Diagnostics[0].Render());

    [Fact]
    public void A_diagnostic_without_a_source_renders_an_empty_line()
        => Assert.Equal("error PM0101 at 1:1\n\n^ m", new Diagnostic("PM0101", "m", null!, new Span(0, 0)).Render());

    [Fact]
    public void A_diagnostic_at_a_leading_line_break_renders_the_empty_first_line()
        => Assert.Equal("error PM0101 at 1:1\n\n^ m", new Diagnostic("PM0101", "m", new Source("\nb"), new Span(0, 0)).Render());

    [Fact]
    public void A_diagnostic_points_at_the_host_document()
    {
        var diagnostic = Parser.Parse(new Source("total >", 7, 11)).Diagnostics[0];
        Assert.Equal(new Position(7, 18), diagnostic.Position);
        Assert.Equal("7:18", diagnostic.Position.ToString());
        Assert.Equal(new Span(7, 7), diagnostic.Span);
        Assert.Equal("error PM0103 at 7:18\ntotal >\n       ^ expected a value after '>', but the expression ended", diagnostic.Render());
    }

    [Theory]
    [InlineData("x ? 1\n 2", "PM0105", 1, 3, "expected ':' after the '?' at 1:3, but found '2'", "expected ':' after the '?' at doc.feature:5:3, but found '2'")]
    [InlineData("f(1,\n (2", "PM0104", 2, 2, "'(' at 2:2 is never closed; expected ')'", "'(' at doc.feature:6:2 is never closed; expected ')'")]
    [InlineData("1 + 'tea", "PM0102", 1, 5, "the string starting at 1:5 is never closed; expected '", "the string starting at doc.feature:5:5 is never closed; expected '")]
    public void A_position_named_in_a_message_is_data_a_host_can_map(string expression, string code, int line, int column, string message, string mapped)
    {
        var diagnostic = Parser.Parse(expression).Diagnostics[0];
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(new Position(line, column), diagnostic.Related);
        Assert.Equal(message, diagnostic.Message);
        Assert.Equal(mapped, diagnostic.MessageWith(static p => $"doc.feature:{p.Line + 4}:{p.Column}"));
        Assert.Equal(message, diagnostic.MessageWith(null!));
    }

    [Fact]
    public void Another_layer_can_name_a_position_as_data_too()
    {
        var source = new Source("Given a\n\"\"\"\nopen", 3, 1);
        var diagnostic = new Diagnostic("PM0611", source, new Span(source.Text.Length, source.Text.Length), new Span(8, 11), at => $"the doc string opened at {at} is never closed");
        Assert.Equal(new Position(4, 1), diagnostic.Related);
        Assert.Equal(new Position(5, 5), diagnostic.Position);
        Assert.Equal("PM0611 the doc string opened at 4:1 is never closed", diagnostic.ToString());
        Assert.Equal("the doc string opened at pets.feature:14:1 is never closed", diagnostic.MessageWith(static p => $"pets.feature:{p.Line + 10}:{p.Column}"));
        Assert.Null(new Diagnostic("PM0611", null!, default, null, static _ => "m").Related);
    }

    [Fact]
    public void A_message_naming_no_other_position_has_none()
    {
        var diagnostic = Parser.Parse("1 +").Diagnostics[0];
        Assert.Null(diagnostic.Related);
        Assert.Equal(diagnostic.Message, diagnostic.MessageWith(static _ => "elsewhere"));
    }

    [Fact]
    public void A_multi_line_expression_renders_only_the_faulty_line()
    {
        var diagnostic = Parser.Parse("[1,\n 2 3]").Diagnostics[0];
        Assert.Equal(new Position(2, 4), diagnostic.Position);
        Assert.Equal("error PM0105 at 2:4\n 2 3]\n   ^ expected ',' or ']', but found '3'", diagnostic.Render());
    }

    [Fact]
    public void A_long_line_is_echoed_in_a_sixty_character_window()
    {
        var text = new string('a', 100) + " +";
        var rendered = Parser.Parse(text).Diagnostics[0].Render().Split('\n');
        Assert.Equal(60, rendered[1].Length);
        Assert.Equal(new string(' ', 60) + "^ expected a value after '+', but the expression ended", rendered[2]);
        Assert.Equal(new string('a', 58) + " +", rendered[1]);

        var middle = Parser.Parse(new string('a', 100) + " ) " + new string('b', 100)).Diagnostics[0].Render().Split('\n');
        Assert.Equal(new string('a', 29) + " ) " + new string('b', 28), middle[1]);
        Assert.Equal(new string(' ', 30) + "^ expected the end of the expression, but found ')'", middle[2]);
    }

    [Fact]
    public void A_fault_on_the_first_of_several_lines_renders_only_that_line()
        => Assert.Equal("error PM0105 at 1:3\na b\n  ^ expected the end of the expression, but found 'b'", Parser.Parse("a b\nc").Diagnostics[0].Render());

    [Fact]
    public void Quoted_input_is_bounded_to_sixty_characters()
        => Assert.Equal(
            "PM0105 expected the end of the expression, but found '" + new string('b', 57) + "...'",
            Parser.Parse("a " + new string('b', 100)).Diagnostics[0].ToString());

    [Theory]
    [InlineData(249, true)]
    [InlineData(250, false)]
    public void Nesting_is_bounded(int depth, bool parses)
    {
        var parens = Parser.Parse(new string('(', depth) + "1" + new string(')', depth));
        Assert.Equal(parses, parens.Succeeded);
        if (!parses)
        {
            Assert.Equal("PM0109 the expression nests more than 250 levels deep", parens.Diagnostics[0].ToString());
        }
    }

    [Theory]
    [InlineData("!")]
    [InlineData("-")]
    [InlineData("[")]
    [InlineData("a[")]
    public void Deep_prefixes_and_brackets_are_bounded(string unit)
        => Assert.Equal("PM0109", Parser.Parse(string.Concat(Enumerable.Repeat(unit, 300)) + "1").Diagnostics[0].Code);

    [Theory]
    [InlineData(" + 1")]
    [InlineData(".b")]
    [InlineData("[0]")]
    [InlineData(" && a")]
    public void Long_chains_are_bounded(string link)
        => Assert.Equal("PM0109", Parser.Parse("a" + string.Concat(Enumerable.Repeat(link, 300))).Diagnostics[0].Code);

    [Theory]
    [InlineData("{0}", true)]          // a chain 250 deep
    [InlineData("{0}.b", false)]       // 251
    [InlineData("{0} + 1", false)]     // the deepest side decides
    [InlineData("[{0}]", false)]
    [InlineData("{{1: {0}}}", false)]
    public void A_tree_deeper_than_the_limit_is_refused(string template, bool parses)
    {
        var parsed = Parser.Parse(string.Format(CultureInfo.InvariantCulture, template, "a" + string.Concat(Enumerable.Repeat(".b", 249))));
        Assert.Equal(parses, parsed.Succeeded);
        if (!parses)
        {
            Assert.Equal("PM0109 the expression nests more than 250 levels deep", parsed.Diagnostics[0].ToString());
        }
    }

    [Theory]
    [InlineData("x")]
    [InlineData("x ? 1 : 2")]
    [InlineData("-x")]
    public void Many_siblings_are_not_nesting(string item)
        => Assert.True(Parser.Parse("[" + string.Join(", ", Enumerable.Repeat(item, 300)) + "]").Succeeded);

    [Fact]
    public void Too_deep_points_at_the_first_level_past_the_limit()
        => Assert.Equal(new Span(249, 250), Parser.Parse(new string('!', 300) + "true").Diagnostics[0].Span); // the whole expression is level 1

    [Fact]
    public void A_null_source_parses_as_empty() => Assert.Equal("PM0103", Parser.Parse((Source)null!).Diagnostics[0].Code);

    [Fact]
    public void A_source_clamps_its_origin_to_one() => Assert.Equal(new Position(1, 1), new Source(null!, 0, -3).Locate(5));

    [Fact]
    public void Locating_matches_counting_line_breaks_from_the_start() =>
        Gen.Select(Gen.String[Gen.Char["ab\n\r"], 0, 40], Gen.Int[-2, 45], Gen.Int[1, 9], Gen.Int[1, 9]).Sample((text, offset, line, column) =>
            new Source(text, line, column).Locate(offset) == Counted(text, offset, line, column));

    [Fact]
    public void A_source_locates_the_same_offset_twice_alike()
    {
        var source = new Source("a\nb", 3, 4);

        Assert.Equal([new Position(4, 1), new Position(4, 1), new Position(3, 5)], [source.Locate(2), source.Locate(2), source.Locate(1)]);
    }

    /// <summary>The definition: walk the text to the offset, a line break starting the next line at column 1.</summary>
    private static Position Counted(string text, int offset, int line, int column)
    {
        for (var i = 0; i < Math.Max(0, Math.Min(offset, text.Length)); i++)
        {
            (line, column) = text[i] == '\n' ? (line + 1, 1) : (line, column + 1);
        }

        return new Position(line, column);
    }
}
