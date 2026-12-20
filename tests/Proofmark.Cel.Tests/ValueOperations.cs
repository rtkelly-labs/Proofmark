using System.Text.RegularExpressions;
using Proofmark.Values;
using Xunit;
using Ops = Proofmark.Values.ValueOperations;

namespace Proofmark.Cel.Tests;

public sealed class ValueOperations
{
    [Theory]
    [InlineData("40 + 2", "42")]
    [InlineData("40u + 2u", "42u")]
    [InlineData("0.5 + 0.25", "0.75")]
    [InlineData("'a' + 'b'", "\"ab\"")]
    [InlineData("b'a' + b'b'", "b\"ab\"")]
    [InlineData("[1] + ['a']", "[1, \"a\"]")]
    [InlineData("9223372036854775807 + 1", "error(PM0301 9223372036854775807 + 1 is out of the int range)")]
    [InlineData("18446744073709551615u + 1u", "error(PM0301 18446744073709551615u + 1u is out of the uint range)")]
    [InlineData("1 + 1.0", "error(PM0305 '+' can't add an int and a double; convert one with int() or double())")]
    [InlineData("null + null", "error(PM0305 '+' can't add null and null)")]
    [InlineData("3 - 5", "-2")]
    [InlineData("5u - 3u", "2u")]
    [InlineData("0u - 1u", "error(PM0301 0u - 1u is out of the uint range)")]
    [InlineData("-9223372036854775808 - 1", "error(PM0301 -9223372036854775808 - 1 is out of the int range)")]
    [InlineData("1.5 - 0.5", "1.0")]
    [InlineData("'a' - 'b'", "error(PM0305 '-' can't subtract a string from a string)")]
    [InlineData("6 * 7", "42")]
    [InlineData("6u * 7u", "42u")]
    [InlineData("1.5 * 2.0", "3.0")]
    [InlineData("5000000000 * 5000000000", "error(PM0301 5000000000 * 5000000000 is out of the int range)")]
    [InlineData("5000000000u * 5000000000u", "error(PM0301 5000000000u * 5000000000u is out of the uint range)")]
    [InlineData("[1] * 2", "error(PM0305 '*' can't multiply a list by an int)")]
    [InlineData("7 / 2", "3")]
    [InlineData("-7 / 2", "-3")]
    [InlineData("7u / 2u", "3u")]
    [InlineData("1.0 / 4.0", "0.25")]
    [InlineData("1.0 / 0.0", "+infinity")]
    [InlineData("-1.0 / 0.0", "-infinity")]
    [InlineData("0.0 / 0.0", "NaN")]
    [InlineData("1 / 0", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("1u / 0u", "error(PM0302 1u / 0 divides by zero)")]
    [InlineData("-9223372036854775808 / -1", "error(PM0301 -9223372036854775808 / -1 is out of the int range)")]
    [InlineData("'a' / 1", "error(PM0305 '/' can't divide a string by an int; convert one with string() or int())")]
    [InlineData("7 % 3", "1")]
    [InlineData("-7 % 3", "-1")]
    [InlineData("7 % -3", "1")]
    [InlineData("7u % 3u", "1u")]
    [InlineData("1 % 0", "error(PM0302 1 % 0 divides by zero)")]
    [InlineData("1u % 0u", "error(PM0302 1u % 0 divides by zero)")]
    [InlineData("-9223372036854775808 % -1", "error(PM0301 -9223372036854775808 % -1 is out of the int range)")]
    [InlineData("1.5 % 1.0", "error(PM0305 '%' can't take the remainder of a double by a double)")]
    [InlineData("-(5)", "-5")]
    [InlineData("-(2.5)", "-2.5")]
    [InlineData("-(-9223372036854775808)", "error(PM0301 -(-9223372036854775808) is out of the int range)")]
    [InlineData("-(1u)", "error(PM0305 '-' can't negate a uint)")]
    [InlineData("-(1 / 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1 / 0) + 1", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("1 + (1 / 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1 / 0) - 1", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1 / 0) * 1", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1 / 0) / 1", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1 / 0) % 1", "error(PM0302 1 / 0 divides by zero)")]
    public void Arithmetic(string expression, string value) => Assert.Equal(value, Scenario.Runs(expression).ToString());

    [Theory]
    [InlineData("1 == 1.0", "true")]
    [InlineData("1 == 1u", "true")]
    [InlineData("1u == 1.0", "true")]
    [InlineData("-1 == 18446744073709551615u", "false")]
    [InlineData("18446744073709551615u == -1", "false")]
    [InlineData("9007199254740993 == 9007199254740992.0", "true")]
    [InlineData("9223372036854775807 < 9223372036854775808.0", "false")]
    [InlineData("9223372036854775807 < 9223372036854777856.0", "true")]
    [InlineData("-1.0 < 0u", "true")]
    [InlineData("18446744073709551615u < 1e20", "true")]
    [InlineData("-9223372036854775808 == -9223372036854775808.0", "true")]
    [InlineData("-9223372036854775808 > -9223372036854777856.0", "true")]
    [InlineData("18446744073709549568u == 18446744073709549568.0", "true")]
    [InlineData("18446744073709549567u < 18446744073709549568.0", "false")]
    [InlineData("9007199254740992 == 9007199254740992.0", "true")]
    [InlineData("1 == 1.5", "false")]
    [InlineData("0.0 / 0.0 == 0.0 / 0.0", "false")]
    [InlineData("1 == 0.0 / 0.0", "false")]
    [InlineData("1 == '1'", "false")]
    [InlineData("null == null", "true")]
    [InlineData("null == 0", "false")]
    [InlineData("'a' == 'a'", "true")]
    [InlineData("b'a' == b'a'", "true")]
    [InlineData("b'a' == b'ab'", "false")]
    [InlineData("true == true", "true")]
    [InlineData("[1, 'a'] == [1u, 'a']", "true")]
    [InlineData("[1, 2] == [1]", "false")]
    [InlineData("[1, 2] == [1, 3]", "false")]
    [InlineData("{'a': 1, 'b': 2} == {'b': 2.0, 'a': 1u}", "true")]
    [InlineData("{'a': 1} == {'a': 2}", "false")]
    [InlineData("{'a': 1} == {'b': 1}", "false")]
    [InlineData("{'a': 1} == {'a': 1, 'b': 2}", "false")]
    [InlineData("{1: 'a'} == {1u: 'a'}", "true")]
    [InlineData("1 != 2", "true")]
    [InlineData("1 != 1u", "false")]
    [InlineData("(1 / 0) == 1", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("1 != (1 / 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("1 < 2", "true")]
    [InlineData("2u < 1u", "false")]
    [InlineData("1 < 1.5", "true")]
    [InlineData("1.5 < 1", "false")]
    [InlineData("-1 < 0u", "true")]
    [InlineData("0u < -1", "false")]
    [InlineData("1u < 2", "true")]
    [InlineData("2 < 1u", "false")]
    [InlineData("1u < 1.5", "true")]
    [InlineData("-1.5 < -1", "true")]
    [InlineData("-1 < -1.5", "false")]
    [InlineData("1 < 1e20", "true")]
    [InlineData("1 > -1e20", "true")]
    [InlineData("18446744073709551615u < 18446744073709551616.0", "false")]
    [InlineData("1 < 0.0 / 0.0", "false")]
    [InlineData("0.0 / 0.0 < 1", "false")]
    [InlineData("0.0 / 0.0 == 1u", "false")]
    [InlineData("2.0 == 2u", "true")]
    [InlineData("1.5 > 1u", "true")]
    [InlineData("0.0 / 0.0 >= 1.0", "false")]
    [InlineData("1u <= 0.0 / 0.0", "false")]
    [InlineData("1u > 0.0 / 0.0", "false")]
    [InlineData("0.0 / 0.0 < 1u", "false")]
    [InlineData("0 == 0u", "true")]
    [InlineData("0u == 0", "true")]
    [InlineData("null >= null", "error(PM0305 '>=' can't compare null with null)")]
    [InlineData("'a' < 'b'", "true")]
    [InlineData("'￿' < '😀'", "true")]
    [InlineData("'😀' < '￿'", "false")]
    [InlineData("'ab' < 'a'", "false")]
    [InlineData("'a' <= 'a'", "true")]
    [InlineData("b'a' < b'b'", "true")]
    [InlineData("b'ab' > b'a'", "true")]
    [InlineData("b'a' >= b'a'", "true")]
    [InlineData("false < true", "true")]
    [InlineData("true > false", "true")]
    [InlineData("[1] < [2]", "error(PM0305 '<' can't compare a list with a list)")]
    [InlineData("null <= null", "error(PM0305 '<=' can't compare null with null)")]
    [InlineData("'a' > 1", "error(PM0305 '>' can't compare a string with an int; convert one with string() or int())")]
    [InlineData("(1 / 0) >= 1", "error(PM0302 1 / 0 divides by zero)")]
    public void Comparison(string expression, string value) => Assert.Equal(value, Scenario.Runs(expression).ToString());

    [Theory]
    [InlineData("size('héllo')", "5")]
    [InlineData("size('😀')", "1")]
    [InlineData("size('a😀b😀')", "4")]
    [InlineData("size(b'ab')", "2")]
    [InlineData("size([1, 2])", "2")]
    [InlineData("size({'a': 1})", "1")]
    [InlineData("size(1)", "error(PM0305 size() needs a string, bytes, a list or a map, but got an int)")]
    [InlineData("size(1 / 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("2 in [1, 2]", "true")]
    [InlineData("2.0 in [1, 2]", "true")]
    [InlineData("3 in [1, 2]", "false")]
    [InlineData("'a' in {'a': 1}", "true")]
    [InlineData("1.0 in {1: 'a'}", "true")]
    [InlineData("1.5 in {1: 'a'}", "false")]
    [InlineData("[1] in {1: 'a'}", "false")]
    [InlineData("1 in 1", "error(PM0305 'in' can't look for an int in an int)")]
    [InlineData("(1 / 0) in [1]", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("[1, 2][1]", "2")]
    [InlineData("[1, 2][1u]", "2")]
    [InlineData("[1, 2][1.0]", "2")]
    [InlineData("[1, 2][2]", "error(PM0304 index 2 is out of range for a list of 2 items)")]
    [InlineData("[1][-1]", "error(PM0304 index -1 is out of range for a list of 1 item)")]
    [InlineData("[1][18446744073709551615u]", "error(PM0304 index 18446744073709551615u is out of range for a list of 1 item)")]
    [InlineData("[1][9223372036854775808u]", "error(PM0304 index 9223372036854775808u is out of range for a list of 1 item)")]
    [InlineData("[1][0.5]", "error(PM0315 a list index must be a whole number, but it was 0.5)")]
    [InlineData("[1][1e19]", "error(PM0304 index 1e+19 is out of range for a list of 1 item)")]
    [InlineData("[1][-1e19]", "error(PM0304 index -1e+19 is out of range for a list of 1 item)")]
    [InlineData("[1][1.0 / 0.0]", "error(PM0315 a list index must be a whole number, but it was +infinity)")]
    [InlineData("[1][0.0 / 0.0]", "error(PM0315 a list index must be a whole number, but it was NaN)")]
    [InlineData("[1]['a']", "error(PM0315 a list index must be a whole number, but it was \"a\")")]
    [InlineData("(1 / 0)[0]", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("[1][1 / 0]", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("{9223372036854775808u: 1}[9223372036854775808.0]", "1")]
    [InlineData("{18446744073709551615u: 1}[18446744073709551616.0]", "error(PM0303 the map has no key 1.8446744073709552e+19)")]
    [InlineData("{'a': 1}['a']", "1")]
    [InlineData("{'a': 1, 'b': [2u, b'c']}", "{\"a\": 1, \"b\": [2u, b\"c\"]}")]
    [InlineData("{1: 'a'}[1u]", "\"a\"")]
    [InlineData("{1u: 'a'}[1.0]", "\"a\"")]
    [InlineData("{9007199254740992: 'a'}[9007199254740992.0]", "\"a\"")]
    [InlineData("{-9223372036854775808: 'a'}[-9223372036854775808.0]", "\"a\"")]
    [InlineData("{1: 'a'}[-1e19]", "error(PM0303 the map has no key -1e+19)")]
    [InlineData("{1: 'a'}[1e20]", "error(PM0303 the map has no key 1e+20)")]
    [InlineData("{true: 'a'}[true]", "\"a\"")]
    [InlineData("{'a': 1}['b']", "error(PM0303 the map has no key \"b\")")]
    [InlineData("{'a': 1}[[1]]", "error(PM0303 the map has no key [1])")]
    [InlineData("'a'[0]", "error(PM0305 '[]' needs a list or a map, but got a string)")]
    [InlineData("{'a': 1}.a", "1")]
    [InlineData("{'a': 1}.b", "error(PM0303 the map has no key \"b\")")]
    [InlineData("(1).a", "error(PM0316 '.a' needs a map, but got an int)")]
    [InlineData("(1 / 0).a", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("has((1).a)", "error(PM0316 '.a' needs a map, but got an int)")]
    [InlineData("has((1 / 0).a)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("{'a': 1, 'a': 2}", "error(PM0308 the map repeats the key \"a\")")]
    [InlineData("{1: 1, 1u: 2}", "error(PM0308 the map repeats the key 1u)")]
    [InlineData("{1.5: 1}", "error(PM0309 a double can't be a map key; keys are ints, uints, bools or strings)")]
    [InlineData("{(1 / 0): 1}", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("{1: (1 / 0)}", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("[1, 1 / 0]", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("x", "error(PM0312 'x' has no value)")]
    [InlineData("foo(1)", "error(PM0313 there is no function 'foo')")]
    [InlineData("foo(1 / 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1 / 0).foo()", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("1.all(x, x)", "error(PM0305 all() needs a list or a map, but got an int)")]
    [InlineData("(1 / 0).all(x, x)", "error(PM0302 1 / 0 divides by zero)")]
    public void Collections(string expression, string value) => Assert.Equal(value, Scenario.Runs(expression).ToString());

    [Theory]
    [InlineData("'tea'.contains('e')", "true")]
    [InlineData("'tea'.contains('x')", "false")]
    [InlineData("'tea'.startsWith('te')", "true")]
    [InlineData("'tea'.endsWith('ea')", "true")]
    [InlineData("'tea'.endsWith(1)", "error(PM0305 endsWith() needs two strings, but got an int)")]
    [InlineData("(1).contains('a')", "error(PM0305 contains() needs two strings, but got an int)")]
    [InlineData("'a'.startsWith(1 / 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("'a'.startsWith(1)", "error(PM0305 startsWith() needs two strings, but got an int)")]
    [InlineData("'a b'", "\"a b\"")]
    [InlineData("b'a b'", "b\"a b\"")]
    [InlineData("b'\\x7f'", "b\"\\x7f\"")]
    [InlineData("'tea'.matches('^t.a$')", "true")]
    [InlineData("'😀'.matches('^.$')", "true")]
    [InlineData("'😀'.matches('^..$')", "false")]
    [InlineData("'a😀'.matches('^.{2}$')", "true")]
    [InlineData("'\\n'.matches('^.$')", "false")]
    [InlineData("'\\n'.matches('(?s)^.$')", "true")]
    [InlineData("'a'.matches('[.]')", "false")]
    [InlineData("'a'.matches(r'\\.')", "false")]
    [InlineData("'é'.matches(r'\\b')", "false")]
    [InlineData("'éa'.matches(r'\\ba')", "true")]
    [InlineData("'é'.matches(r'^\\B')", "true")]
    [InlineData("'a'.matches(r'^\\B')", "false")]
    [InlineData("'\\b'.matches(r'[\\b]')", "true")]
    [InlineData("'a'.matches('^a$')", "true")]
    [InlineData("'a\\n'.matches('^a$')", "false")]
    [InlineData("'a\\n'.matches('(?m)^a$')", "true")]
    [InlineData("'a\\n'.matches('(?m:^a$)')", "true")]
    [InlineData("'a\\n'.matches('(?m)(?-m)^a$')", "false")]
    [InlineData("'a\\n'.matches('(?-m:^a$)')", "false")]
    [InlineData("'$'.matches(r'\\$')", "true")]
    [InlineData("'$'.matches('[$]')", "true")]
    [InlineData("'a'.matches('(a)')", "true")]
    [InlineData("'a'.matches(')')", "error(PM0310 matches() can't use \")\": it isn't a valid regular expression)")]
    [InlineData("matches('tea', 'x')", "false")]
    [InlineData("'5'.matches(r'^\\d$')", "true")]
    [InlineData("'١'.matches(r'^\\d$')", "false")]
    [InlineData("'١'.matches(r'^\\D$')", "true")]
    [InlineData("'5'.matches(r'^\\D$')", "false")]
    [InlineData("'a'.matches(r'^\\w$')", "true")]
    [InlineData("'ñ'.matches(r'^\\w$')", "false")]
    [InlineData("'ñ'.matches(r'^\\W$')", "true")]
    [InlineData("'a'.matches(r'^\\W$')", "false")]
    [InlineData("' '.matches(r'^\\s$')", "true")]
    [InlineData("'\\u00a0'.matches(r'^\\s$')", "false")]
    [InlineData("'\\u00a0'.matches(r'^\\S$')", "true")]
    [InlineData("' '.matches(r'^\\S$')", "false")]
    [InlineData("'5'.matches(r'^[\\d]$')", "true")]
    [InlineData("'١'.matches(r'^[\\d]$')", "false")]
    [InlineData("'١'.matches(r'^[\\D]$')", "true")]
    [InlineData("'ñ'.matches(r'^[\\w]$')", "false")]
    [InlineData("'ñ'.matches(r'^[\\W]$')", "true")]
    [InlineData("'\\u00a0'.matches(r'^[\\s]$')", "false")]
    [InlineData("'\\u00a0'.matches(r'^[\\S]$')", "true")]
    [InlineData("'١'.matches(r'^[^\\d]$')", "true")]
    [InlineData("']'.matches(r'^[]\\d]$')", "true")]
    [InlineData("'['.matches(r'^[[\\d]$')", "true")]
    [InlineData("r'\\d'.matches(r'^\\\\d$')", "true")]
    [InlineData("'a'.matches(r'\\')", "error(PM0310 matches() can't use \"\\\\\": it isn't a valid regular expression)")]
    [InlineData("'a'.matches(r'\\d[')", "error(PM0310 matches() can't use \"\\\\d[\": it isn't a valid regular expression)")]
    [InlineData("'a'.matches(r'\\d[^')", "error(PM0310 matches() can't use \"\\\\d[^\": it isn't a valid regular expression)")]
    [InlineData("'tea'.matches('(')", "error(PM0310 matches() can't use \"(\": it isn't a valid regular expression)")]
    [InlineData("'tea'.matches(1)", "error(PM0305 matches() needs two strings, but got an int)")]
    [InlineData("(1).matches('a')", "error(PM0305 matches() needs two strings, but got an int)")]
    [InlineData("'a'.matches(1 / 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("'aa'.matches('(a)\\\\1')", "error(PM0310 matches() can't use \"(a)\\\\1\": it isn't a valid regular expression)")]
    [InlineData("'ab'.matches('a(?=b)')", "error(PM0310 matches() can't use \"a(?=b)\": it isn't a valid regular expression)")]
    [InlineData("'a'.matches('(a{100}){100}')", "error(PM0310 matches() can't use \"(a{100}){100}\": it isn't a valid regular expression)")]
    [InlineData("('a' + 'a').matches('^(a+)+$')", "true")]
    public void Strings(string expression, string value) => Assert.Equal(value, Scenario.Runs(expression).ToString());

    [Fact]
    public void Unsupported_pattern_constructs_fail_for_bound_patterns()
    {
        foreach (var pattern in new[] { @"(a)\1", @"(?<letter>a)\k<letter>", "(?=a)", "(?!b)", "(?<=a)", "(?<!b)", "(?<" })
        {
            var bindings = new Dictionary<string, Value> { ["p"] = Value.Of(pattern) };
            Assert.Equal("PM0310", Assert.IsType<ErrorValue>(Scenario.Runs("matches('aa', p)", bindings)).Code);
            Assert.Equal("PM0310", Assert.IsType<ErrorValue>(Scenario.Runs("'aa'.matches(p)", bindings)).Code);
        }
    }

    [Fact]
    public void A_pattern_slower_than_its_limit_is_an_error()
        => Assert.Equal(
            "error(PM0311 matches() gave up on \"(a+)+$\": it took longer than a second)",
            Ops.Matches(Value.Of(new string('a', 10_000_000) + "!"), Value.Of("(a+)+$"), TimeSpan.FromTicks(1)).ToString());

    [Fact]
    public void Patterns_run_in_linear_time_so_nested_repeats_never_backtrack()
    {
        // (a+)+$ on 5,000 a's and a '!' backtracks exponentially; the non-backtracking engine answers at once.
        Assert.Equal(RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, Ops.PatternEngine);
        Assert.Equal("false", Ops.Matches(Value.Of(new string('a', 5000) + "!"), Value.Of("(a+)+$")).ToString());
    }

    [Fact]
    public void A_runtime_without_the_linear_engine_backtracks_within_its_time_limit()
    {
        Assert.Equal(RegexOptions.CultureInvariant, Ops.Engine(static _ => throw new ArgumentOutOfRangeException("options")));
        Assert.Equal(RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, Ops.Engine(static _ => { }));
    }

    [Fact]
    public void Option_groups_and_invalid_patterns_translate_without_throwing()
    {
        static ErrorValue Error(string pattern) => Assert.IsType<ErrorValue>(Ops.Matches(Value.Of("a"), Value.Of(pattern), TimeSpan.FromSeconds(1)));
        Assert.Equal("PM0310", Error("(?$").Code);
        Assert.Equal("PM0310", Error("(?m$").Code);
        Assert.Equal("PM0310", Error("$(?m").Code);
        Assert.Equal("PM0310", Error("$)").Code);
        Assert.Equal("PM0310", Error("$(").Code);
        Assert.Equal("PM0310", Error("(?m<)").Code);
        Assert.Equal("true", Ops.Matches(Value.Of("a"), Value.Of("(?:a)$")).ToString());
        Assert.Equal("true", Ops.Matches(Value.Of("a"), Value.Of("(?<name>a)$")).ToString());
        Assert.Equal("true", Ops.Matches(Value.Of("A"), Value.Of("(?i)a$")).ToString());
        Assert.Equal("false", Ops.Matches(Value.Of("a"), Value.Of("$(?:a)")).ToString());
        Assert.Equal("true", Ops.Matches(Value.Of("a"), Value.Of("(a)$")).ToString());
    }

    [Theory]
    [InlineData("int(5u)", "5")]
    [InlineData("int(18446744073709551615u)", "error(PM0306 int(18446744073709551615u) is out of the int range)")]
    [InlineData("int(2.9)", "2")]
    [InlineData("int(-2.9)", "-2")]
    [InlineData("int(1e99)", "error(PM0306 int(1e+99) is out of the int range)")]
    [InlineData("int(-9223372036854775808.0)", "error(PM0306 int(-9.223372036854776e+18) is out of the int range)")]
    [InlineData("int(0.0 / 0.0)", "error(PM0306 int(NaN) is out of the int range)")]
    [InlineData("int('-12')", "-12")]
    [InlineData("int('x')", "error(PM0307 int(\"x\") can't be read as an int)")]
    [InlineData("int('aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa')", "error(PM0307 int(\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\") can't be read as an int)")]
    [InlineData("int(5)", "5")]
    [InlineData("int(true)", "error(PM0305 int() needs an int, a uint, a double, a string or a timestamp, but got a bool)")]
    [InlineData("uint(5)", "5u")]
    [InlineData("uint(0)", "0u")]
    [InlineData("uint(0.5)", "0u")]
    [InlineData("uint(18446744073709551616.0)", "error(PM0306 uint(1.8446744073709552e+19) is out of the uint range)")]
    [InlineData("uint(-1)", "error(PM0306 uint(-1) is out of the uint range)")]
    [InlineData("uint(2.9)", "2u")]
    [InlineData("uint(-1.0)", "error(PM0306 uint(-1.0) is out of the uint range)")]
    [InlineData("uint(6.022e23)", "error(PM0306 uint(6.022e+23) is out of the uint range)")]
    [InlineData("uint('7')", "7u")]
    [InlineData("uint('-7')", "error(PM0307 uint(\"-7\") can't be read as a uint)")]
    [InlineData("uint(7u)", "7u")]
    [InlineData("uint([])", "error(PM0305 uint() needs an int, a uint, a double or a string, but got a list)")]
    [InlineData("double(2)", "2.0")]
    [InlineData("double(18446744073709551615u)", "1.8446744073709552e+19")]
    [InlineData("double('1e3')", "1000.0")]
    [InlineData("double('-inf')", "-infinity")]
    [InlineData("double('inf')", "+infinity")]
    [InlineData("double('+Infinity')", "+infinity")]
    [InlineData("double('NaN')", "NaN")]
    [InlineData("double('x')", "error(PM0307 double(\"x\") can't be read as a double)")]
    [InlineData("double(2.5)", "2.5")]
    [InlineData("double(null)", "error(PM0305 double() needs an int, a uint, a double or a string, but got null)")]
    [InlineData("string(-456)", "\"-456\"")]
    [InlineData("string(9876u)", "\"9876\"")]
    [InlineData("string(true)", "\"true\"")]
    [InlineData("string(false)", "\"false\"")]
    [InlineData("string('a')", "\"a\"")]
    [InlineData("string(b'abc')", "\"abc\"")]
    [InlineData("string(b'\\303\\277')", "\"ÿ\"")]
    [InlineData("string(b'\\000\\xff')", "error(PM0314 string() needs bytes that are valid UTF-8)")]
    [InlineData("string([])", "error(PM0305 string() needs a number, a bool, a string, bytes, a timestamp or a duration, but got a list)")]
    [InlineData("bytes('ÿ')", "b\"\\xc3\\xbf\"")]
    [InlineData("bytes(b'a')", "b\"a\"")]
    [InlineData("bytes(1)", "error(PM0305 bytes() needs a string or bytes, but got an int)")]
    [InlineData("bool('t')", "true")]
    [InlineData("bool('FALSE')", "false")]
    [InlineData("bool(true)", "true")]
    [InlineData("bool('yes')", "error(PM0307 bool(\"yes\") can't be read as a bool)")]
    [InlineData("bool(1)", "error(PM0305 bool() needs a bool or a string, but got an int)")]
    [InlineData("int(1 / 0)", "error(PM0302 1 / 0 divides by zero)")]
    public void Conversions(string expression, string value) => Assert.Equal(value, Scenario.Runs(expression).ToString());

    [Theory]
    [InlineData(123.456, "123.456")]
    [InlineData(0.5, "0.5")]
    [InlineData(-4.5e-3, "-0.0045")]
    [InlineData(1.0, "1")]
    [InlineData(0.0, "0")]
    [InlineData(-0.0, "-0")]
    [InlineData(123456.0, "123456")]
    [InlineData(1234567.0, "1.234567e+06")]
    [InlineData(1e21, "1e+21")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001, "1e-05")]
    [InlineData(1.5e-300, "1.5e-300")]
    [InlineData(100.0, "100")]
    [InlineData(double.NaN, "NaN")]
    [InlineData(double.PositiveInfinity, "+Inf")]
    [InlineData(double.NegativeInfinity, "-Inf")]
    public void A_double_becomes_its_shortest_string(double number, string text)
        => Assert.Equal(text, ((StringValue)Ops.ToText(Value.Of(number))).Text);

    [Fact]
    public void Macro_operations_take_evaluated_items()
    {
        var items = Value.List(Value.Of(1L), Value.Of(2L), Value.Of(3L));
        Assert.Equal("true", Ops.All(items, static x => Ops.Greater(x, Value.Of(0L))).ToString());
        Assert.Equal("true", Ops.Exists(items, static x => Ops.Equal(x, Value.Of(2L))).ToString());
        Assert.Equal("true", Ops.ExistsOne(items, static x => Ops.Equal(x, Value.Of(2L))).ToString());
        Assert.Equal("[2, 4, 6]", Ops.Map(items, static x => Ops.Multiply(x, Value.Of(2L))).ToString());
        Assert.Equal("[20, 30]", Ops.Map(items, static x => Ops.Greater(x, Value.Of(1L)), static x => Ops.Multiply(x, Value.Of(10L))).ToString());
        Assert.Equal("[1, 3]", Ops.Filter(items, static x => Ops.NotEqual(x, Value.Of(2L))).ToString());
        Assert.Equal("error(PM0305 all() needs a bool condition, but got an int)", Ops.All(items, static x => x).ToString());
        Assert.Equal("error(PM0305 all() needs a bool condition, but got an int)", Ops.All(Value.List(Value.Of(1L), Value.Of("a")), static x => x).ToString());
        Assert.Equal("error(PM0305 exists_one() needs a bool condition, but got an int)", Ops.ExistsOne(items, static x => x).ToString());
        Assert.Equal("error(PM0305 map() needs a bool filter, but got an int)", Ops.Map(items, static x => x, static x => x).ToString());
        Assert.Equal("error(PM0305 map() needs a list or a map, but got an int)", Ops.Filter(Value.Of(1L), static x => x).ToString());
        Assert.Equal("error(PM0305 exists_one() needs a list or a map, but got an int)", Ops.ExistsOne(Value.Of(1L), static x => x).ToString());
        Assert.Equal("error(PM0305 exists() needs a list or a map, but got null)", Ops.Exists(Value.Null, static x => x).ToString());
        Assert.Equal("error(x y)", Ops.Map(items, static _ => Value.Error("x", "y")).ToString());
        Assert.Equal("error(x y)", Ops.ExistsOne(Value.Error("x", "y"), static x => x).ToString());
    }

    [Fact]
    public void Conditional_evaluates_only_the_branch_chosen()
    {
        Assert.Equal("1", Ops.Conditional(Value.True, static () => Value.Of(1L), static () => throw new InvalidOperationException()).ToString());
        Assert.Equal("2", Ops.Conditional(Value.False, static () => throw new InvalidOperationException(), static () => Value.Of(2L)).ToString());
        Assert.Equal("null", Ops.Conditional(Value.True, null!, null!).ToString());
        Assert.Equal("null", Ops.Conditional(Value.False, null!, null!).ToString());
        Assert.Equal("error(PM0305 '?' needs a bool condition, but got an int)", Ops.Conditional(Value.Of(1L), null!, null!).ToString());
        Assert.Equal("error(x y)", Ops.Conditional(Value.Error("x", "y"), null!, null!).ToString());
    }

    [Fact]
    public void Values_are_made_from_dotnet_values()
    {
        Assert.Equal("null", Value.Of((string?)null).ToString());
        Assert.Equal("null", Value.OfBytes(null).ToString());
        Assert.Equal("[]", Value.List((IEnumerable<Value>)null!).ToString());
        Assert.Equal("[null]", Value.List([null!]).ToString());
        Assert.Equal("{}", Value.Map(null!).ToString());
        Assert.Equal("error(PM0309 null can't be a map key; keys are ints, uints, bools or strings)", Value.Map([new(null!, null!)]).ToString());
        Assert.Equal("[1, 2u, 2.5, \"a\", b\"a\", true, null]", Value.List(Value.Of(1L), Value.Of(2UL), Value.Of(2.5), Value.Of("a"), Value.OfBytes([0x61]), Value.Of(true), Value.Null).ToString());
        var map = (MapValue)Value.Map([new(Value.Of("a"), Value.Of(1L))]);
        Assert.Equal(1, map.Count);
        Assert.Equal("a", ((StringValue)map.Entries[0].Key).Text);
        Assert.True(map.TryGet(Value.Of("a"), out var found) && found.Equals(Value.Of(1L)));
        Assert.False(map.TryGet(Value.Of(1.5), out _));
        Assert.Equal(97, ((BytesValue)Value.OfBytes([97])).Bytes[0]);
        Assert.Equal(2, ((ListValue)Value.List(Value.Of(1L), Value.Of(2L))).Items.Count);
        Assert.Equal(ValueKind.Error, Value.Error("a", "b").Kind);
        Assert.Equal("PM0302", Value.Error("PM0302", "m").Code);
        Assert.Equal("m", Value.Error("PM0302", "m").Message);
        var prefix = new Prefix<Value>([Value.Of(1L), Value.Of(2L)], null);
        Assert.Equal("[1, 2]", Value.List(prefix).ToString());
        Assert.Equal(Value.Error("x", "y"), Value.List([Value.Of(1L), Value.Error("x", "y")]));
        Assert.Equal("[null]", Value.ListOwned([null!]).ToString());
        Assert.Equal(Value.Error("x", "y"), Value.ListOwned([Value.Error("x", "y")]));
        Assert.Equal("{}", Value.Map(Enumerable.Empty<KeyValuePair<Value, Value>>()).ToString());
        var projected = (MapValue)Value.Map([new(Value.Of("a"), Value.Of(1L))]);
        Assert.Equal(projected, Value.Map(projected.Entries));
    }

    [Theory]
    [InlineData(ValueKind.Null, "null", null)]
    [InlineData(ValueKind.Bool, "a bool", "bool")]
    [InlineData(ValueKind.Int, "an int", "int")]
    [InlineData(ValueKind.Uint, "a uint", "uint")]
    [InlineData(ValueKind.Double, "a double", "double")]
    [InlineData(ValueKind.String, "a string", "string")]
    [InlineData(ValueKind.Bytes, "bytes", "bytes")]
    [InlineData(ValueKind.List, "a list", null)]
    [InlineData(ValueKind.Map, "a map", null)]
    [InlineData(ValueKind.Error, "an error", null)]
    public void Messages_name_every_kind(ValueKind kind, string described, string? conversion)
    {
        Assert.Equal(described, Wording.Describe(kind));
        Assert.Equal(conversion, Wording.Conversion(kind));
    }

    [Fact]
    public void Value_identity_is_kind_and_content()
    {
        Value[] values =
        [
            Value.Null, Value.True, Value.False, Value.Of(1L), Value.Of(1UL), Value.Of(1.0), Value.Of(double.NaN), Value.Of("a"), Value.OfBytes([1]),
            Value.List(Value.Of(1L)), Value.Map([new(Value.Of("a"), Value.Of(1L))]), Value.Map([new(Value.Of(1L), Value.Of(1L))]), Value.Error("a", "b"), Value.Error("a", "c"),
        ];
        for (var i = 0; i < values.Length; i++)
        {
            for (var j = 0; j < values.Length; j++)
            {
                Assert.Equal(i == j, values[i].Equals(values[j]));
                Assert.Equal(i == j, values[i].Equals((object)values[j]));
            }
        }

        Assert.Equal(Value.Of(double.NaN), Value.Of(double.NaN));
        Assert.Equal(Value.Of("a").GetHashCode(), Value.Of("a").GetHashCode());
        Assert.All(values, v => Assert.Equal(v.GetHashCode(), v.GetHashCode()));
        Assert.False(Value.Null.Equals((object)"null"));
        Assert.False(Value.Map([new(Value.Of(1L), Value.Of(1L))]).Equals(Value.Map([new(Value.Of(1UL), Value.Of(1L))])));
        Assert.False(Value.Map([new(Value.Of(1L), Value.Of(1L))]).Equals(Value.Map([new(Value.Of(1L), Value.Of(2L))])));
    }

    [Fact]
    public void A_shared_list_still_compares_each_NaN_by_language_rules()
    {
        var list = Value.List(Value.Of(double.NaN));
        var shared = Value.List(list, list);
        Assert.Equal(Value.List(list, list), shared);
        Assert.Equal(Value.False, Ops.Equal(shared, shared));
    }

    [Fact]
    public void A_map_hashes_its_entries_in_any_order_and_keeps_its_own_copy()
    {
        var map = (MapValue)Value.Map([new(Value.Of("a"), Value.Of(1L)), new(Value.Of("b"), Value.Of(2L))]);
        Assert.Equal(map.GetHashCode(), Value.Map([new(Value.Of("b"), Value.Of(2L)), new(Value.Of("a"), Value.Of(1L))]).GetHashCode());
        Assert.NotEqual(map.GetHashCode(), Value.Map([new(Value.Of("a"), Value.Of(1L)), new(Value.Of("b"), Value.Of(3L))]).GetHashCode());
        Assert.NotEqual(map.GetHashCode(), Value.Map([new(Value.Of("a"), Value.Of(1L)), new(Value.Of("c"), Value.Of(2L))]).GetHashCode());
        Assert.True(map.Entries is not System.Collections.IList { IsReadOnly: false });
    }

    [Fact]
    public void Lists_and_bytes_hash_their_content()
    {
        Assert.Equal(Value.List(Value.Of(1L), Value.Of(2L)).GetHashCode(), Value.List(Value.Of(1L), Value.Of(2L)).GetHashCode());
        Assert.NotEqual(Value.List(Value.Of(1L), Value.Of(2L)).GetHashCode(), Value.List(Value.Of(1L), Value.Of(3L)).GetHashCode());
        Assert.NotEqual(Value.List(Value.Of(1L), Value.Of(2L)).GetHashCode(), Value.List(Value.Of(2L), Value.Of(1L)).GetHashCode());
        Assert.Equal(Value.OfBytes([1, 2]).GetHashCode(), Value.OfBytes([1, 2]).GetHashCode());
        Assert.NotEqual(Value.OfBytes([1, 2]).GetHashCode(), Value.OfBytes([1, 3]).GetHashCode());
        Assert.NotEqual(Value.OfBytes([1, 2]).GetHashCode(), Value.OfBytes([2, 1]).GetHashCode());
    }

    [Fact]
    public void A_list_or_bytes_value_hands_out_a_read_only_view()
    {
        var list = (ListValue)Value.List(Value.Of(1L));
        var joined = (ListValue)Ops.Add(list, list);
        var bytes = (BytesValue)Value.OfBytes([1]);
        Assert.All<object>([list.Items, joined.Items, bytes.Bytes], static items => Assert.True(items is not System.Collections.IList { IsReadOnly: false }));
        Assert.True(((ListValue)Scenario.Runs("[1, 2].map(x, x)")).Items is not System.Collections.IList { IsReadOnly: false });
    }

    [Fact]
    public void Shared_graph_comparison_is_bounded()
    {
        var shared = Value.List(Value.Of(0L));
        for (var i = 0; i < 28; i++)
        {
            shared = Value.List(shared, shared);
        }

        Assert.Equal("true", Ops.Equal(shared, shared).ToString());
        Assert.Equal("false", Ops.NotEqual(shared, shared).ToString());
        Assert.Equal("true", Ops.In(shared, Value.List(shared)).ToString());
        Assert.Equal("false", Ops.Equal(shared, Value.List(shared, Value.Of(1L))).ToString());
        Assert.Equal("true", Ops.Equal(Value.Map([new(Value.Of("x"), shared)]), Value.Map([new(Value.Of("x"), shared)])).ToString());
        var sharedMap = Value.Map([new(Value.Of("k"), Value.Of(1L))]);
        var repeatedMap = Value.List(sharedMap, sharedMap);
        Assert.Equal("true", Ops.Equal(repeatedMap, repeatedMap).ToString());
    }

    [Fact]
    public void Shared_graph_structural_equality_and_hashes_are_bounded()
    {
        var left = Value.List(Value.Of(0L));
        var right = Value.List(Value.Of(0L));
        for (var i = 0; i < 24; i++)
        {
            left = Value.List(left, left);
            right = Value.List(right, right);
        }

        Assert.True(left.Equals(left));
        Assert.True(left.Equals(right));
        Assert.True(left.Equals((object)right));
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
        Assert.False(left.Equals(null));
        Assert.False(left.Equals(Value.Map([])));
        Assert.False(Value.Map([]).Equals(left));
        var map = Value.Map([new(Value.Of("k"), left)]);
        var maps = Value.List(map, map);
        Assert.True(maps.Equals(Value.List(map, map)));
        Assert.Equal(maps.GetHashCode(), Value.List(map, map).GetHashCode());
        Assert.True(Value.List(Value.Of(1L)).Equals(Value.List(Value.Of(1L))));
        Assert.False(Value.List(Value.Of(1L)).Equals(Value.List(Value.Of(2L))));
        Assert.False(Value.List(Value.Of(1L)).Equals(Value.List()));
        Assert.Equal(Value.List(Value.Of(1L), Value.Of(2L)).GetHashCode(), Value.List(Value.Of(1L), Value.Of(2L)).GetHashCode());
        Assert.Equal(Value.Map([new(Value.Of("k"), Value.List(Value.Of(1L)))]).GetHashCode(), Value.Map([new(Value.Of("k"), Value.List(Value.Of(1L)))]).GetHashCode());

        var nestedLeft = Value.List(Value.List(Value.Of(1L)), Value.List(Value.Of(1L)));
        var nestedRight = Value.List(Value.List(Value.Of(1L)), Value.List(Value.Of(2L)));
        Assert.False(nestedLeft.Equals(nestedRight));
        var leafLeft = Value.List(Value.Of(1L));
        var leafRight = Value.List(Value.Of(1L));
        Assert.True(Value.Map([new(Value.Of("k"), leafLeft)]).Equals(Value.Map([new(Value.Of("k"), leafRight)])));
        Assert.False(Value.Map([new(Value.Of("k"), leafLeft)]).Equals(Value.Map([new(Value.Of("k"), Value.List(Value.Of(2L)))])));
        Assert.False(Value.Map([new(Value.Of("k"), leafLeft)]).Equals(Value.Map([])));
        var mapLeft = Value.Map([new(Value.Of("k"), leafLeft)]);
        var mapRight = Value.Map([new(Value.Of("k"), leafRight)]);
        Assert.True(Value.List(mapLeft, mapLeft).Equals(Value.List(mapRight, mapRight)));
    }

    [Fact]
    public void Bounded_rendering_stops_at_the_prefix_limit()
    {
        Value[] values =
        [
            Value.Null, Value.True, Value.False, Value.Of(1L), Value.Of(2UL), Value.Of(2.5),
            Value.Of("\"\\\n\r\t\u0001\u007fz"),
            Value.OfBytes([0, (byte)'"', (byte)'\\', (byte)'A', 0x7f]),
            Value.List(),
            Value.List(Value.Of(1L)),
            Value.List(Value.Of(1L), Value.Of("x")),
            Value.Map([]),
            Value.Map([new(Value.Of("k"), Value.Of(1L))]),
            Value.Error("E", "m"),
        ];
        foreach (var value in values)
        {
            Assert.Equal(Quoting.Bounded(value.ToString()), Quoting.Bounded(value));
        }

        var longString = Value.Of(new string('a', 59) + "\"z");
        Assert.Equal(Quoting.Bounded(longString.ToString()), Quoting.Bounded(longString));
        Assert.EndsWith("…", Quoting.Bounded(longString), StringComparison.Ordinal);
        var longBytes = Value.OfBytes(Enumerable.Repeat((byte)0, 40));
        Assert.Equal(Quoting.Bounded(longBytes.ToString()), Quoting.Bounded(longBytes));
        var longList = Value.List(Enumerable.Range(0, 50).Select(static i => Value.Of((long)i)));
        Assert.Equal(Quoting.Bounded(longList.ToString()), Quoting.Bounded(longList));
        Assert.EndsWith("…", Quoting.Bounded(longList), StringComparison.Ordinal);
        var longMap = Value.Map(Enumerable.Range(0, 30).Select(static i => new KeyValuePair<Value, Value>(Value.Of((long)i), Value.Of("value"))));
        Assert.Equal(Quoting.Bounded(longMap.ToString()), Quoting.Bounded(longMap));
        var longError = Value.Error("CODE", new string('m', 70));
        Assert.Equal(Quoting.Bounded(longError.ToString()), Quoting.Bounded(longError));
        Assert.Equal(string.Empty, Quoting.Bounded((Value)null!));
    }
}
