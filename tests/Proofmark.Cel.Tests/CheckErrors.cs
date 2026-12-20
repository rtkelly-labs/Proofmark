using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

public sealed class CheckErrors
{
    private static readonly Shape Data = Shape.Empty
        .WithVariable("n", ExprType.Int)
        .WithVariable("d", ExprType.Double)
        .WithVariable("u", ExprType.Uint)
        .WithVariable("s", ExprType.String)
        .WithVariable("xs", ExprType.ListOf(ExprType.Int))
        .WithVariable("m", ExprType.MapOf(ExprType.String, ExprType.Int))
        .WithVariable("im", ExprType.MapOf(ExprType.Int, ExprType.Int))
        .WithVariable("j", ExprType.Dyn);

    [Theory]
    [InlineData("x", "PM0201 'x' isn't declared; the names are: d, im, j, m, n, s, u, xs")]
    [InlineData("'a' + 1", "PM0202 '+' can't add a string and an int; convert one with string() or int()")]
    [InlineData("1 + 1.0", "PM0202 '+' can't add an int and a double; convert one with int() or double()")]
    [InlineData("[1] + 1", "PM0202 '+' can't add a list of ints and an int")]
    [InlineData("n - s", "PM0202 '-' can't subtract a string from an int; convert one with int() or string()")]
    [InlineData("n * d", "PM0202 '*' can't multiply an int by a double; convert one with int() or double()")]
    [InlineData("n / u", "PM0202 '/' can't divide an int by a uint; convert one with int() or uint()")]
    [InlineData("d % d", "PM0202 '%' can't take the remainder of a double by a double")]
    [InlineData("s < n", "PM0202 '<' can't compare a string with an int; convert one with string() or int()")]
    [InlineData("[1] <= [2]", "PM0202 '<=' can't compare a list of ints with a list of ints")]
    [InlineData("null > 1", "PM0202 '>' can't compare null with an int")]
    [InlineData("1 >= true", "PM0202 '>=' can't compare an int with a bool; convert one with int() or bool()")]
    [InlineData("1 in s", "PM0202 'in' can't look for an int in a string; convert one with int() or string()")]
    [InlineData("'a' in xs", "PM0202 'in' can't look for a string in a list of ints")]
    [InlineData("foo(1)", "PM0203 there is no function 'foo'")]
    [InlineData("s.foo()", "PM0203 a string has no function 'foo'")]
    [InlineData("j.foo()", "PM0203 there is no function 'foo'")]
    [InlineData("size(1)", "PM0204 size() can't take an int; it takes a string, bytes, a list or a map")]
    [InlineData("size(1, 2)", "PM0204 size() can't take (an int, an int); it takes a string, bytes, a list or a map")]
    [InlineData("s.contains(1)", "PM0204 contains() on a string can't take an int; it takes a string")]
    [InlineData("n.contains('a')", "PM0204 contains() on an int can't take a string; it takes a string")]
    [InlineData("int(true)", "PM0204 int() can't take a bool; it takes an int, a uint, a double, a string or a timestamp")]
    [InlineData("int()", "PM0204 int() can't take nothing; it takes an int, a uint, a double, a string or a timestamp")]
    [InlineData("1 && true", "PM0205 the left side of '&&' must be a bool, but it is an int")]
    [InlineData("true || 's'", "PM0205 the right side of '||' must be a bool, but it is a string")]
    [InlineData("!1", "PM0205 the operand of '!' must be a bool, but it is an int")]
    [InlineData("n ? 1 : 2", "PM0205 the condition of '?' must be a bool, but it is an int")]
    [InlineData("n.a", "PM0206 '.a' needs a map, but got an int")]
    [InlineData("has(n.a)", "PM0206 '.a' needs a map, but got an int")]
    [InlineData("im.a", "PM0206 '.a' needs a map, but got a map")]
    [InlineData("xs['a']", "PM0207 a list index must be an int, but it is a string")]
    [InlineData("m[1]", "PM0207 the map's key must be a string, but the index is an int")]
    [InlineData("s[0]", "PM0207 '[]' can't index a string; it indexes a list or a map")]
    [InlineData("1 == 1.0", "PM0208 '==' compares an int with a double; write 1.0 == 1.0, or convert with double()")]
    [InlineData("1.0 != 1", "PM0208 '!=' compares a double with an int; write 1.0 != 1.0, or convert with double()")]
    [InlineData("n == 1u", "PM0208 '==' compares an int with a uint; write n == 1, or convert with int()")]
    [InlineData("u == 1", "PM0208 '==' compares a uint with an int; write u == 1u, or convert with uint()")]
    [InlineData("n == d", "PM0208 '==' compares an int with a double; convert one with int() or double()")]
    [InlineData("n == 1.5", "PM0208 '==' compares an int with a double; convert one with int() or double()")]
    [InlineData("u == -1", "PM0208 '==' compares a uint with an int; convert one with uint() or int()")]
    [InlineData("1u == 1.0", "PM0208 '==' compares a uint with a double; write 1.0 == 1.0, or convert with double()")]
    [InlineData("n == 18446744073709551615u", "PM0208 '==' compares an int with a uint; convert one with int() or uint()")]
    [InlineData("1 == 's'", "PM0209 '==' compares an int with a string, which are never equal")]
    [InlineData("[1] == ['a']", "PM0209 '==' compares a list of ints with a list of strings, which are never equal")]
    [InlineData("true ? 1 : 'a'", "PM0210 the branches of '?' give an int and a string; make them the same type")]
    [InlineData("{1.5: 1}", "PM0211 a map key must be an int, uint, bool or string, but this one is a double")]
    [InlineData("n.all(x, x)", "PM0212 all() ranges over a list or a map, but got an int")]
    [InlineData("xs.all(x, x)", "PM0213 all() needs a bool condition, but it is an int")]
    [InlineData("xs.exists(x, x)", "PM0213 exists() needs a bool condition, but it is an int")]
    [InlineData("xs.exists_one(x, x)", "PM0213 exists_one() needs a bool condition, but it is an int")]
    [InlineData("xs.all(x, true) && x > 0", "PM0201 'x' isn't declared; the names are: d, im, j, m, n, s, u, xs")]
    [InlineData("1 == 1u", "PM0208 '==' compares an int with a uint; write 1u == 1u, or convert with uint()")]
    [InlineData("0 == 1u", "PM0208 '==' compares an int with a uint; write 0u == 1u, or convert with uint()")]
    [InlineData("9223372036854775807u == 1", "PM0208 '==' compares a uint with an int; write 9223372036854775807 == 1, or convert with int()")]
    [InlineData("xs.filter(x, x)", "PM0213 filter() needs a bool condition, but it is an int")]
    [InlineData("xs.map(x, x, x)", "PM0213 map() needs a bool condition, but it is an int")]
    [InlineData("-'a'", "PM0214 '-' can't negate a string")]
    [InlineData("-1u", "PM0214 '-' can't negate a uint")]
    public void Rejects_with_exact_text(string expression, string diagnostic) => Scenario.Rejected(expression, diagnostic, Data);

    [Theory]
    [InlineData("1 + 2", "int")]
    [InlineData("1u + 2u", "uint")]
    [InlineData("1.0 / 2.0", "double")]
    [InlineData("'a' + s", "string")]
    [InlineData("b'a' + b'b'", "bytes")]
    [InlineData("xs + [1]", "list(int)")]
    [InlineData("[] + [1]", "list(int)")]
    [InlineData("[1, 'a']", "list(dyn)")]
    [InlineData("[[1], []]", "list(list(int))")]
    [InlineData("[j, 1]", "list(dyn)")]
    [InlineData("[1, j]", "list(dyn)")]
    [InlineData("[[1], ['a'], [2]]", "list(list(dyn))")]
    [InlineData("[{'a': 1}, {'a': 'b'}, {'a': 2}]", "list(map(string, dyn))")]
    [InlineData("{1: j, 2: 1}", "map(int, dyn)")]
    [InlineData("[j, 1].exists(e, e == 'a')", "bool")]
    [InlineData("(true ? j : 1) == 'a'", "bool")]
    [InlineData("{'a': 1}", "map(string, int)")]
    [InlineData("{'a': 1, 2: 's'}", "map(dyn, dyn)")]
    [InlineData("{'a': [1], 'b': []}", "map(string, list(int))")]
    [InlineData("{}", "map(dyn, dyn)")]
    [InlineData("1 < 1.5", "bool")]
    [InlineData("u < n", "bool")]
    [InlineData("xs[0]", "int")]
    [InlineData("xs[0u]", "int")]
    [InlineData("m['a']", "int")]
    [InlineData("m.a", "int")]
    [InlineData("has(m.a)", "bool")]
    [InlineData("j.a.b", "dyn")]
    [InlineData("has(j.a)", "bool")]
    [InlineData("j + 1", "int")]
    [InlineData("j == 1.0", "bool")]
    [InlineData("j.contains('a')", "bool")]
    [InlineData("j.all(x, x)", "bool")]
    [InlineData("j.map(x, x)", "list(dyn)")]
    [InlineData("j ? 1 : 2", "int")]
    [InlineData("true ? j : 2", "dyn")]
    [InlineData("1 in xs", "bool")]
    [InlineData("'a' in m", "bool")]
    [InlineData("x == null", "bool")]
    [InlineData("null == 1", "bool")]
    [InlineData("xs.map(x, x * 2)", "list(int)")]
    [InlineData("xs.map(x, x > 1, 'a')", "list(string)")]
    [InlineData("xs.filter(x, x > 1)", "list(int)")]
    [InlineData("m.exists_one(k, k == 'a')", "bool")]
    [InlineData("size(xs) + xs.size() + s.size()", "int")]
    [InlineData("s.matches('a') && matches(s, 'a')", "bool")]
    [InlineData("int(u) + int(d) + int(s)", "int")]
    [InlineData("string(b'a')", "string")]
    [InlineData("-d", "double")]
    [InlineData("!true", "bool")]
    public void Types_what_checks(string expression, string type)
    {
        var shape = Data.WithVariable("x", ExprType.Null);
        var result = Checker.Check(Parser.Parse(expression), shape);
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal(type, result.Type.ToString());
    }

    [Fact]
    public void Diagnostics_cascade_no_further_than_their_cause()
    {
        Scenario.Rejected("x + 1 + y", "PM0201 'x' isn't declared; nothing is declared here\nPM0201 'y' isn't declared; nothing is declared here");
        Scenario.Rejected("x == 1 && size(x) > 0 && x[0] && (x ? 1 : 2) == 1", "PM0201 'x' isn't declared; nothing is declared here\nPM0201 'x' isn't declared; nothing is declared here\nPM0201 'x' isn't declared; nothing is declared here\nPM0201 'x' isn't declared; nothing is declared here");
        Scenario.Rejected("true ? x : 1", "PM0201 'x' isn't declared; nothing is declared here");
        Scenario.Rejected("size(x) + 'a'", "PM0201 'x' isn't declared; nothing is declared here");
        Scenario.Rejected("(x == 1) + 'a'", "PM0201 'x' isn't declared; nothing is declared here");
        Scenario.Rejected("x.size()", "PM0201 'x' isn't declared; nothing is declared here");
    }

    [Fact]
    public void An_operator_diagnostic_points_at_the_operator()
    {
        var diagnostic = Checker.Check(Parser.Parse("(n)  +  'a'"), Data).Diagnostics[0];
        Assert.Equal(new Span(5, 6), diagnostic.Span);
        Assert.Equal(new Span(4, 6), Checker.Check(Parser.Parse("1.0 == 1"), Data).Diagnostics[0].Span);
    }

    [Fact]
    public void An_operator_in_a_comment_is_not_the_operator()
    {
        Assert.Equal(
            "error PM0202 at 2:1\n+ 'a'\n^ '+' can't add an int and a string; convert one with int() or string()",
            Checker.Check(Parser.Parse("1 // +\n+ 'a'"), Data).Diagnostics[0].Render());
        Assert.Equal(
            "error PM0208 at 2:3\n  == 1.0 // ==\n  ^ '==' compares an int with a double; write 1.0 == 1.0, or convert with double()",
            Checker.Check(Parser.Parse("1 // ==\n  == 1.0 // =="), Data).Diagnostics[0].Render());
    }

    [Fact]
    public void A_list_of_names_is_bounded_to_ten()
    {
        var shape = Enumerable.Range(0, 12).Aggregate(Shape.Empty, (s, i) => s.WithVariable($"v{i:00}", ExprType.Int));
        Scenario.Rejected("x", "PM0201 'x' isn't declared; the names are: v00, v01, v02, v03, v04, v05, v06, v07, v08, v09 and 2 more", shape);
        var ten = Enumerable.Range(0, 10).Aggregate(Shape.Empty, (s, i) => s.WithVariable($"v{i:00}", ExprType.Int));
        Scenario.Rejected("x", "PM0201 'x' isn't declared; the names are: v00, v01, v02, v03, v04, v05, v06, v07, v08, v09", ten);
    }

    [Fact]
    public void A_list_of_overloads_is_bounded_to_ten()
    {
        var shape = Enumerable.Range(0, 12).Aggregate(Shape.Empty, (s, i) => s.WithFunction(new FunctionOverload("f", null, Enumerable.Repeat(ExprType.Int, i).ToList(), ExprType.Int)));
        Assert.EndsWith("or (an int, an int, an int, an int, an int, an int, an int, an int, an int) and 2 more", Checker.Check(Parser.Parse("f('a')"), shape).Diagnostics[0].Message, StringComparison.Ordinal);
        var ten = Enumerable.Range(0, 10).Aggregate(Shape.Empty, (s, i) => s.WithFunction(new FunctionOverload("f", null, Enumerable.Repeat(ExprType.Int, i).ToList(), ExprType.Int)));
        Assert.EndsWith("or (an int, an int, an int, an int, an int, an int, an int, an int, an int)", Checker.Check(Parser.Parse("f('a')"), ten).Diagnostics[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refused_parse_gives_its_own_diagnostics_back()
    {
        var result = Checker.Check(Parser.Parse("1 +"), Shape.Empty);
        Assert.False(result.Succeeded);
        Assert.Equal("PM0103", result.Diagnostics[0].Code);
        Assert.Equal(ExprType.Error, Checker.Check((ParseResult)null!, Shape.Empty).Type);
        Assert.Empty(Checker.Check((ParseResult)null!, Shape.Empty).Diagnostics);
    }

    [Fact]
    public void Trees_built_in_code_check_too()
    {
        Assert.Equal(ExprType.Int, Checker.Check(new CallExpr(null, Operators.Add, [new ConstantExpr(Value.Of(1L)), new ConstantExpr(Value.Of(2L))]), null!, null!).Type);
        Assert.Equal("list(dyn)", Checker.Check(new ConstantExpr(Value.List()), new Source(""), Shape.Empty).Type.ToString());
        Assert.Equal("map(dyn, dyn)", Checker.Check(new ConstantExpr(Value.Map([])), new Source(""), Shape.Empty).Type.ToString());
        Assert.Equal(ExprType.Error, Checker.Check(new ConstantExpr(Value.Error("PM0302", "x")), new Source(""), Shape.Empty).Type);
        Assert.Equal("PM0202", Checker.Check(new CallExpr(null, Operators.Add, [new ConstantExpr(Value.Of(1L)), new ConstantExpr(Value.Of("a"))]), new Source(""), Shape.Empty).Diagnostics[0].Code);
    }

    [Fact]
    public void Join_takes_the_specific_side_where_dyn_means_not_yet_known_and_unify_widens()
    {
        var listDyn = ExprType.ListOf(ExprType.Dyn);
        var listInt = ExprType.ListOf(ExprType.Int);
        Assert.Equal(ExprType.Error, Types.Join(ExprType.Error, ExprType.Int));
        Assert.Equal(ExprType.Error, Types.Join(ExprType.Int, ExprType.Error));
        Assert.Equal(ExprType.Int, Types.Join(ExprType.Dyn, ExprType.Int));
        Assert.Equal(ExprType.Int, Types.Join(ExprType.Int, ExprType.Dyn));
        Assert.Equal(ExprType.Int, Types.Join(ExprType.Int, ExprType.Int));
        Assert.Equal(ExprType.Dyn, Types.Join(ExprType.Int, ExprType.String));
        Assert.Equal(listInt, Types.Join(listDyn, listInt));
        Assert.Equal(ExprType.MapOf(ExprType.String, ExprType.Int), Types.Join(ExprType.MapOf(ExprType.String, ExprType.Dyn), ExprType.MapOf(ExprType.Dyn, ExprType.Int)));
        Assert.Equal(listDyn, Types.Unify(listDyn, listInt));
        Assert.Equal(ExprType.Error, Types.Unify(ExprType.Int, ExprType.Error));
        Assert.Equal(ExprType.Error, Types.Unify(ExprType.Error, ExprType.Int));
    }

    [Fact]
    public void Operators_built_in_code_with_a_receiver_or_the_wrong_arity_are_plain_function_calls()
    {
        static ConstantExpr C(Value v) => new(v);
        static string Check(Expr e) => string.Join(" | ", Checker.Check(e, new Source("x"), Shape.Empty).Diagnostics.Select(static d => d.ToString()));
        Assert.Equal("PM0203 an int has no function '_&&_'", Check(new CallExpr(C(Value.Of(1L)), Operators.And, [C(Value.True), C(Value.True)])));
        Assert.Equal("PM0203 there is no function '!_'", Check(new CallExpr(null, Operators.Not, [C(Value.True), C(Value.True)])));
        Assert.Equal("PM0203 an int has no function '_+_'", Check(new CallExpr(C(Value.Of(1L)), Operators.Add, [C(Value.Of(1L)), C(Value.Of("a"))])));
        Assert.Equal("PM0204 _[_]() can't take an int; it takes (a list, an int), (a list, a uint), (a map, a value), (an optional, an int) or (an optional, a value)", Check(new CallExpr(null, Operators.Index, [C(Value.Of(1L))])));
        Assert.Equal("PM0204 -_() can't take (an int, an int); it takes an int or a double", Check(new CallExpr(null, Operators.Negate, [C(Value.Of(1L)), C(Value.Of(1L))])));
        Assert.Equal("PM0203 there is no function '_?_:_'", Check(new CallExpr(null, Operators.Conditional, [C(Value.True)])));
        Assert.Equal("PM0203 there is no function '_==_'", Check(new CallExpr(null, Operators.Equal, [C(Value.True)])));
        Assert.Equal("PM0407 a lambda can only be an argument to a call or the value of a definition", Check(new LambdaExpr(["x"], C(Value.True))));
        Assert.StartsWith(
            "PM0204 _>_() can't take (a uint, a lambda); it takes ",
            Check(new CallExpr(null, Operators.Greater, [C(Value.Of(1UL)), new LambdaExpr(["x"], C(Value.True))])),
            StringComparison.Ordinal);
        Assert.Equal(
            "PM0204 -_() can't take a lambda; it takes an int or a double",
            Check(new CallExpr(null, Operators.Negate, [new LambdaExpr(["x"], C(Value.True))])));
        Scenario.Rejected("{x: 1}", "PM0201 'x' isn't declared; nothing is declared here");
        Assert.Equal(ExprType.Bool, Checker.Check(new CallExpr(null, Operators.NotStrictlyFalse, [C(Value.True)]), new Source("x"), Shape.Empty).Type);
        Assert.True(Types.Compatible(ExprType.Int, ExprType.Error));
        Assert.True(Types.Compatible(ExprType.Int, ExprType.Dyn));
        Assert.True(Types.Compatible(ExprType.Error, ExprType.Int));
        Assert.True(Types.Fits(ExprType.Error, ExprType.Int, []));
        Assert.True(Types.Fits(ExprType.Int, ExprType.Dyn, []));
        Scenario.Rejected("{null: 1}", "PM0211 a map key must be an int, uint, bool or string, but this one is null");
        Scenario.Rejected("[x, 1]", "PM0201 'x' isn't declared; nothing is declared here");
        Scenario.Rejected("x == 1", "PM0201 'x' isn't declared; nothing is declared here");
        Scenario.Rejected("'a'.contains(x)", "PM0201 'x' isn't declared; nothing is declared here");
        Assert.Equal("list(map(string, dyn))", Checker.Check(Parser.Parse("[{'a': 1}, {'a': 'b'}]"), Shape.Empty).Type.ToString());
        var parsed = Parser.Parse("1 + 'a'").Expression!;
        Assert.Equal(new Span(2, 3), Checker.Check(parsed, new Source("1"), Shape.Empty).Diagnostics[0].Span);
    }

    [Theory]
    [InlineData("dyn", "a value of any type", null)]
    [InlineData("T", "a value", null)]
    [InlineData("error", "an error", null)]
    [InlineData("null_type", "null", null)]
    [InlineData("bytes", "bytes", "bytes")]
    [InlineData("list(int)", "a list of ints", null)]
    [InlineData("list(bytes)", "a list of bytes", null)]
    [InlineData("list(list(int))", "a list of lists", null)]
    [InlineData("list(map(int, int))", "a list of maps", null)]
    [InlineData("list(() -> int)", "a list of functions", null)]
    [InlineData("list(T)", "a list", null)]
    [InlineData("() -> int", "a function", null)]
    public void Messages_name_every_type(string type, string described, string? conversion)
    {
        var t = type switch
        {
            "dyn" => ExprType.Dyn,
            "T" => ExprType.ParameterOf("T"),
            "error" => ExprType.Error,
            "null_type" => ExprType.Null,
            "bytes" => ExprType.Bytes,
            "list(int)" => ExprType.ListOf(ExprType.Int),
            "list(bytes)" => ExprType.ListOf(ExprType.Bytes),
            "list(list(int))" => ExprType.ListOf(ExprType.ListOf(ExprType.Int)),
            "list(map(int, int))" => ExprType.ListOf(ExprType.MapOf(ExprType.Int, ExprType.Int)),
            "list(() -> int)" => ExprType.ListOf(ExprType.FunctionOf(ExprType.Int)),
            "list(T)" => ExprType.ListOf(ExprType.ParameterOf("T")),
            _ => ExprType.FunctionOf(ExprType.Int),
        };
        Assert.Equal(type, t.ToString());
        Assert.Equal(described, t.Describe());
        Assert.Equal(conversion, t.Conversion());
    }

    [Fact]
    public void A_comprehension_built_in_code_checks_node_by_node()
    {
        var result = new IdentifierExpr("@r");
        var loop = new ComprehensionExpr(
            "x", new ListExpr([new ConstantExpr(Value.Of(1L))]), "@r", new ConstantExpr(Value.Of(0L)), new ConstantExpr(Value.True),
            new CallExpr(null, Operators.Add, [result, new IdentifierExpr("x")]), result, new CallExpr(null, "sum", []));
        Assert.Equal(ExprType.Int, Checker.Check(loop, new Source(""), Shape.Empty).Type);
        var bad = new ComprehensionExpr("x", new ListExpr([]), "@r", new ConstantExpr(Value.Of(0L)), new ConstantExpr(Value.Of(1L)), result, result, new CallExpr(null, "sum", []));
        Assert.Equal("PM0205 the loop condition must be a bool, but it is an int", Checker.Check(bad, new Source(""), Shape.Empty).Diagnostics[0].ToString());
        Assert.Equal("PM0201 '@r' isn't declared; nothing is declared here", Checker.Check(new ListExpr([loop, result]), new Source(""), Shape.Empty).Diagnostics[0].ToString());
        Assert.Equal("PM0201 'x' isn't declared; nothing is declared here", Checker.Check(new ListExpr([loop, new IdentifierExpr("x")]), new Source(""), Shape.Empty).Diagnostics[0].ToString());
        var running = new ComprehensionExpr("x", new ListExpr([new ConstantExpr(Value.Of(1L))]), "@r", new ConstantExpr(Value.Of(0L)), new ConstantExpr(Value.True), loop.Step, result, loop.Macro);
        Assert.Equal("1", Evaluation.Evaluator.Evaluate(running, new Dictionary<string, Value>()).ToString());
        var x = new IdentifierExpr("x");
        var stops = new ComprehensionExpr(
            "x", new ListExpr([new ConstantExpr(Value.Of(1L)), new ConstantExpr(Value.Of(2L))]), "@r", new ConstantExpr(Value.Of(0L)),
            new CallExpr(null, Operators.NotEqual, [x, new ConstantExpr(Value.Of(1L))]), new CallExpr(null, Operators.Add, [result, x]), result, loop.Macro);
        Assert.Equal("0", Evaluation.Evaluator.Evaluate(stops, new Dictionary<string, Value>()).ToString());
        var acc = new IdentifierExpr("@s");
        var nested = new ComprehensionExpr(
            "y", new ListExpr([new ConstantExpr(Value.Of(1L))]), "@s", new ConstantExpr(Value.Of(0L)),
            new ConstantExpr(Value.True), new CallExpr(null, Operators.Add, [acc, loop]), acc, new CallExpr(null, "sum", []));
        Assert.Equal(ExprType.Int, Checker.Check(nested, new Source(""), Shape.Empty).Type);
        var pairLoop = new ComprehensionExpr(
            "k", new ListExpr([new ConstantExpr(Value.Of(1L))]), "@r", new ConstantExpr(Value.Of(0L)),
            new ConstantExpr(Value.True), new CallExpr(null, Operators.Add, [result, new IdentifierExpr("v")]), result, new CallExpr(null, "sum", []), variable2: "v");
        Assert.Equal(ExprType.Int, Checker.Check(pairLoop, new Source(""), Shape.Empty).Type);
    }

    [Fact]
    public void Comprehension_scopes_shadow_and_refine_optional_macros_without_leaking()
    {
        var shape = Shape.Empty
            .WithVariable("xs", ExprType.ListOf(ExprType.MapOf(ExprType.String, ExprType.Int)))
            .WithVariable("m", ExprType.MapOf(ExprType.String, ExprType.Int));
        Assert.Equal(ExprType.ListOf(ExprType.Bool), Checker.Check(Parser.Parse("xs.map(x, m.a == x.a)"), shape).Type);
        Assert.Equal(ExprType.OptionalOf(ExprType.Int), Checker.Check(Parser.Parse("optional.of(1).optMap(v, v)"), Shape.Empty).Type);
        Assert.Equal(ExprType.ListOf(ExprType.OptionalOf(ExprType.Int)), Checker.Check(Parser.Parse("[optional.of(1)].map(o, o.optMap(v, v))"), Shape.Empty).Type);
    }

    [Fact]
    public void A_code_built_loop_checks_its_variable_scope_like_the_evaluator()
    {
        var outer = Shape.Empty.WithVariable("x", ExprType.String);
        var loop = new ComprehensionExpr(
            "x", new ListExpr([new ConstantExpr(Value.Of(1L))]), "@r",
            new IdentifierExpr("x"), new ConstantExpr(Value.True), new IdentifierExpr("@r"), new IdentifierExpr("x"), new CallExpr(null, "sum", []));
        var result = Checker.Check(loop, new Source(""), outer);
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal(ExprType.String, result.Type);
    }

    [Theory]
    [InlineData("all")]
    [InlineData("exists")]
    [InlineData("exists_one")]
    [InlineData("filter")]
    [InlineData("map")]
    public void A_macro_built_in_code_with_the_wrong_arity_checks_the_explicit_loop(string macro)
    {
        var loop = new ComprehensionExpr(
            "x", new ListExpr([new ConstantExpr(Value.Of(1L))]), "@r", new ConstantExpr(Value.Of(0L)), new ConstantExpr(Value.True),
            new CallExpr(null, Operators.Add, [new IdentifierExpr("@r"), new IdentifierExpr("x")]), new IdentifierExpr("@r"), new CallExpr(null, macro, []));
        var result = Checker.Check(loop, new Source(""), Shape.Empty);
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal(ExprType.Int, result.Type);
    }

    [Fact]
    public void An_empty_loop_preserves_a_dynamic_initial_value()
    {
        var loop = new ComprehensionExpr(
            "x", new ListExpr([]), "@r", new IdentifierExpr("seed"), new ConstantExpr(Value.True),
            new ConstantExpr(Value.Of(1L)), new IdentifierExpr("@r"), new CallExpr(null, "all", []));
        var result = Checker.Check(loop, new Source(""), Shape.Empty.WithVariable("seed", ExprType.Dyn));
        Assert.True(result.Succeeded);
        Assert.Equal(ExprType.Dyn, result.Type);
        var seed = Value.Of("unchanged");
        Assert.Equal(seed, Evaluation.Evaluator.Evaluate(loop, new Dictionary<string, Value> { ["seed"] = seed }));
    }

    [Fact]
    public void A_macro_label_cannot_override_an_explicit_loop()
    {
        var parsed = Assert.IsType<ComprehensionExpr>(Parser.Parse("[1].all(x, true)").Expression);
        var loop = new ComprehensionExpr(parsed.Variable, parsed.Range, parsed.Accumulator, parsed.Initial,
            parsed.Condition, parsed.Step, new ConstantExpr(Value.Of("wrong")), parsed.Macro);

        var check = Checker.Check(loop, new Source(""), Shape.Empty);
        Assert.True(check.Succeeded);
        Assert.Equal(ExprType.String, check.Type);
        Assert.Equal(Value.Of("wrong"), Evaluation.Evaluator.Evaluate(loop, new Dictionary<string, Value>()));
        Assert.StartsWith("@loop(", Printer.Print(loop), StringComparison.Ordinal);
        Assert.NotEqual(parsed, new ComprehensionExpr(parsed.Variable, parsed.Range, parsed.Accumulator,
            parsed.Initial, parsed.Condition, parsed.Step, parsed.Result, parsed.Macro));
    }

    [Fact]
    public void A_code_built_loop_condition_must_be_a_bool()
    {
        static ComprehensionExpr Loop() => new(
            "x", new ListExpr([new ConstantExpr(Value.Of(0L))]), "@r", new ConstantExpr(Value.Of(0L)), new IdentifierExpr("p"),
            new ConstantExpr(Value.Of(1L)), new IdentifierExpr("@r"), new CallExpr(null, "sum", []));

        Assert.Equal("error(x y)", Evaluation.Evaluator.Evaluate(Loop(), new Dictionary<string, Value> { ["p"] = Value.Error("x", "y") }).ToString());
        Assert.Equal(
            "error(PM0305 sum() needs a bool condition, but got an int)",
            Evaluation.Evaluator.Evaluate(Loop(), new Dictionary<string, Value> { ["p"] = Value.Of(1L) }).ToString());
    }

    [Fact]
    public void A_variable_has_the_type_it_was_declared_with()
    {
        Assert.Equal(ExprType.Int, Checker.Check(Parser.Parse("n"), Shape.Empty.WithVariable("n", ExprType.Int)).Type);
        Assert.Equal(ExprType.Dyn, Checker.Check(Parser.Parse("n"), Shape.Empty.WithVariable("n", null!)).Type);
    }

    [Fact]
    public void Shape_functions_add_to_the_built_ins()
    {
        var shape = Shape.Empty
            .WithFunction(new FunctionOverload("Some", null, [ExprType.ParameterOf("T")], ExprType.MapOf(ExprType.String, ExprType.ParameterOf("T"))))
            .WithFunction(new FunctionOverload("size", null, [ExprType.Bool], ExprType.Int))
            .WithFunction(new FunctionOverload("Some", null, [ExprType.String], ExprType.Int))
            .WithFunction(null!);
        Assert.Equal("map(string, int)", Checker.Check(Parser.Parse("Some(2)"), shape).Type.ToString());
        Assert.Equal(ExprType.Int, Checker.Check(Parser.Parse("size(true)"), shape).Type);
        Assert.Equal("Some(T) -> map(string, T)", shape.Functions("Some")[0].ToString());
        Assert.Equal("Some(string) -> int", shape.Functions("Some")[1].ToString());
        Assert.Equal("string.contains(string) -> bool", new FunctionOverload("contains", ExprType.String, [ExprType.String], ExprType.Bool).ToString());
        Assert.Empty(shape.Functions("none"));
        Assert.Equal(ExprType.Dyn, Shape.Empty.WithVariable("a", null!).Variable("a"));

        var extended = shape.WithFunction(new FunctionOverload("Add", ExprType.ListOf(ExprType.String), [ExprType.String], ExprType.Bool));
        Assert.Equal(ExprType.Bool, Checker.Check(Parser.Parse("xs.Add('a')"), extended.WithVariable("xs", ExprType.ListOf(ExprType.String))).Type);
        Assert.False(Checker.Check(Parser.Parse("1.Some(2)"), extended).Succeeded);
        var mixed = Shape.Empty
            .WithFunction(new FunctionOverload("dual", null, [], ExprType.Int))
            .WithFunction(new FunctionOverload("dual", ExprType.Int, [], ExprType.Int));
        Assert.Equal(ExprType.Int, Checker.Check(Parser.Parse("dual()"), mixed).Type);
    }

    [Fact]
    public void Function_overloads_and_shapes_snapshot_and_expose_only_read_only_collections()
    {
        var parameters = new List<ExprType> { ExprType.Int };
        var overload = new FunctionOverload("f", null, parameters, ExprType.Int);
        parameters[0] = ExprType.String;
        Assert.Equal("f(int) -> int", overload.ToString());

        var replacement = new List<ExprType> { ExprType.String };
        var updated = overload with { Parameters = replacement };
        replacement[0] = ExprType.Bool;
        Assert.Equal("f(string) -> int", updated.ToString());

        var shape = Shape.Empty.WithFunction(overload).WithFunction(new FunctionOverload("f", null, [ExprType.String], ExprType.Int));
        var functions = shape.Functions("f");
        Assert.Equal(2, functions.Count);
        _ = Assert.Throws<NotSupportedException>(() => ((ICollection<FunctionOverload>)functions).Clear());
        var other = shape.WithVariable("v", ExprType.Int);
        _ = Assert.Throws<NotSupportedException>(() => ((ICollection<FunctionOverload>)other.Functions("f")).Clear());
        Assert.Equal(2, shape.Functions("f").Count);

        var builtins = Builtins.Of("size");
        Assert.NotEmpty(builtins);
        _ = Assert.Throws<NotSupportedException>(() => ((ICollection<FunctionOverload>)builtins).Clear());
        Assert.NotEmpty(Builtins.Of("size"));
    }

    [Fact]
    public void Types_print_in_cels_notation_and_compare_by_shape()
    {
        Assert.Equal("(int, string) -> bool", ExprType.FunctionOf(ExprType.Bool, ExprType.Int, ExprType.String).ToString());
        Assert.Equal("map(string, dyn)", ExprType.MapOf(ExprType.String, null!).ToString());
        Assert.Equal("list(dyn)", ExprType.ListOf(null!).ToString());
        Assert.Equal("() -> dyn", ExprType.FunctionOf(null!, null!).ToString());
        Assert.Equal("null_type bool uint bytes error", string.Join(" ", new[] { ExprType.Null, ExprType.Bool, ExprType.Uint, ExprType.Bytes, ExprType.Error }.Select(t => t.ToString())));
        Assert.True(ExprType.ListOf(ExprType.Int).Equals((object)ExprType.ListOf(ExprType.Int)));
        Assert.False(ExprType.Int.Equals(null));
        Assert.Equal(ExprType.ListOf(ExprType.Int).GetHashCode(), ExprType.ListOf(ExprType.Int).GetHashCode());
        Assert.Equal("A", ExprType.ParameterOf("A").ToString());
    }
}
