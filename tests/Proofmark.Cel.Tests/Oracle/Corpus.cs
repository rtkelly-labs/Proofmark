using Proofmark.Expressions;

namespace Proofmark.Cel.Tests.Oracle;

internal static class EdgeCorpus
{
    public static readonly string[] Valid =
    [
        "1", "-1", "0x2a", "-0x2a", "9223372036854775807", "-9223372036854775808",
        "1u", "18446744073709551615u", "1.5", ".5", "1e3", "1.5e-3", "-0.0",
        "true", "false", "null", "'a'", "\"a\"", "r\"\\d\"", "b\"ab\"", "\"\"\"triple\"\"\"",
        "\"\\n\\u0041\\x41\"", "b\"\\xff\"",
        "x", ".x", "a.b", "a.b.c", "headers.`content-type`", "a.`true`", "has(a.b)", "has(headers.`content-type`)",
        "a.?b", "a.`b-c`.d", "a.?`b-c`", "1.`f`", "1.f", "-1.f", "-1.5.f",
        "[]", "[1]", "[1, 2, 3]", "[1,]", "[[1], [2, 3]]", "[?optional.of(1), 2]",
        "{}", "{\"a\": 1}", "{\"a\": 1,}", "{1: \"a\", true: \"b\"}", "{?\"a\": optional.of(1), \"b\": 2}",
        "f()", "f(1)", "f(1,)", "size([1, 2])", "[1,2][0]", "a[?0]", "optional.of(1)", "optional.none()",
        "optional.ofNonZeroValue(1)", "f(1).g(2)", ".f(1)", "\"a\".size()", "size(\"a\")",
        "1 + 2 * 3", "(1 + 2) * 3", "1 - (2 - 3)", "1 < 2 == true", "a && b || c", "!a", "!!a",
        "- -1", "--1", "-(1)", "1--1", "true ? 1 : 2", "a ? b : c ? d : e", "(a ? b : c) ? d : e",
        "1 in [1,2]", "1u in [1u]", "a.contains(b)", "\"a\".startsWith(\"a\")",
        "\"a\".endsWith(\"a\")", "\"a\".matches(\"a\")", "((((1))))",
        "xs.all(x, x > 0)", "xs.exists(x, x > 0)", "xs.exists_one(x, x > 0)", "xs.existsOne(i, x, x > 0)",
        "xs.map(x, x + 1)", "xs.map(x, x > 0, x + 1)", "xs.filter(x, x > 0)", "xs.transformList(i, x, x + i)",
        "xs.transformList(i, x, x > 0, x + i)", "m.transformMap(k, v, v)", "m.transformMap(k, v, v > 0, v)",
        "m.all(k, v, v > 0)", "m.exists(k, v, v > 0)", "xs.all(i, x, i + x > 0)", "o.optMap(v, v + 1)",
        "o.optFlatMap(v, optional.of(v))", "xs.all(x, xs.exists(y, y > x))",
        "1 + // sum\n 2", "\n  1\n +\n2 // end", "// c\n1", "a.`hello world`",
    ];

    public static readonly (string Text, string Code)[] Negative =
    [
        ("a ? b ? c : d : e", "PM0105"),
    ];
}
