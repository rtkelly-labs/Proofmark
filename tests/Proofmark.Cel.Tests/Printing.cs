using CsCheck;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Print then parse gives the same tree (a CsCheck law), with only the parentheses precedence needs.</summary>
public sealed class Printing
{
    private static readonly string[] Names = ["a", "b", "xs", "order", "@result"];
    private static readonly string[] Binary =
    [
        Operators.Add, Operators.Subtract, Operators.Multiply, Operators.Divide, Operators.Remainder, Operators.Equal, Operators.NotEqual,
        Operators.Less, Operators.LessOrEqual, Operators.Greater, Operators.GreaterOrEqual, Operators.And, Operators.Or, Operators.In, Operators.Index, Operators.OptionalIndex,
    ];

    private static readonly Gen<Value> Literals = Gen.OneOf(
        Gen.Long.Select(Value.Of),
        Gen.ULong.Select(Value.Of),
        Gen.Double.Where(static d => !double.IsNaN(d) && !double.IsInfinity(d)).Select(Value.Of),
        Gen.String.Select(Value.Of),
        Gen.Byte.Array[0, 4].Select(static b => Value.OfBytes(b)),
        Gen.Bool.Select(Value.Of),
        Gen.Const(Value.Null));

    private static readonly Gen<string> Name = Gen.OneOf(Names[..4].Select(Gen.Const).ToArray());

    private static readonly Gen<Expr> Trees = Gen.Recursive<Expr>((depth, tree) =>
    {
        Gen<Expr> leaf = Gen.OneOf<Expr>(Literals.Select(static v => (Expr)new ConstantExpr(v)), Name.Select(static n => (Expr)new IdentifierExpr(n)));
        if (depth > 4)
        {
            return leaf;
        }

        var lambda = Gen.Select(Name.Array[0, 2], tree, static (p, body) => (Expr)new LambdaExpr(p.Distinct(StringComparer.Ordinal).ToArray(), body));
        var argument = Gen.Frequency((4, tree), (1, lambda));
        return Gen.OneOf(
            leaf,
            Gen.Select(Gen.OneOf(Binary.Select(Gen.Const).ToArray()), tree, tree, static (op, l, r) => (Expr)new CallExpr(null, op, [l, r])),
            tree.Select(static t => (Expr)new CallExpr(null, Operators.Not, [t])),
            tree.Select(static t => (Expr)new CallExpr(null, Operators.Negate, [t])),
            Gen.Select(tree, tree, tree, static (c, t, f) => (Expr)new CallExpr(null, Operators.Conditional, [c, t, f])),
            Gen.Select(tree, Name, Gen.Bool, static (o, f, test) => (Expr)new SelectExpr(o, f, test)),
            Gen.Select(Gen.OneOf(Gen.Const("f"), Gen.Const("size")), argument.Array[0, 3], Name.Array[0, 3], static (f, a, n) => (Expr)new CallExpr(null, f, a, names: Named(a, n))),
            Gen.Select(tree, Gen.OneOf(Gen.Const("g"), Gen.Const("contains")), argument.Array[0, 2], Name.Array[0, 2], static (t, f, a, n) => (Expr)new CallExpr(t, f, a, names: Named(a, n))),
            Gen.Select(tree, Name, static (o, f) => (Expr)new CallExpr(null, Operators.OptionalSelect, [o, new ConstantExpr(Value.Of(f))])),
            Gen.Select(tree.Array[0, 3], Gen.Int[0, 3].Array[0, 2], static (e, optional) => (Expr)new ListExpr(e, optionalIndices: optional)),
            Gen.Select(tree, tree, Gen.Bool).Array[0, 2].Select(static e => (Expr)new MapExpr(e.Select(static p => new MapEntry(p.Item1, p.Item2) { IsOptional = p.Item3 }).ToArray())),
            Gen.Select(tree, Gen.OneOf(Gen.Const("all"), Gen.Const("exists"), Gen.Const("exists_one"), Gen.Const("map"), Gen.Const("filter"), Gen.Const("optMap"), Gen.Const("optFlatMap")), tree, static (range, macro, body)
                => Spec.Parse($"({Printer.Print(range)}).{macro}(x, {Printer.Print(body)})").Expression!));
    });

    /// <summary>Distinct names for at most all of the arguments, so the call is one the parser could have read.</summary>
    private static string[] Named(Expr[] arguments, string[] names) => [.. names.Distinct(StringComparer.Ordinal).Take(arguments.Length)];

    [Fact]
    public void Print_then_parse_gives_the_same_tree() => Trees.Sample(
        static tree =>
        {
            var printed = Printer.Print(tree);
            var parsed = Spec.Parse(printed);
            Assert.True(parsed.Succeeded, printed + "\n" + string.Join("\n", parsed.Diagnostics));
            Assert.Equal(tree, parsed.Expression);
            Assert.Equal(tree.GetHashCode(), parsed.Expression!.GetHashCode());
        },
        iter: 2000,
        print: Printer.Print);

    [Theory]
    [InlineData("(1 + 2) * 3", "(1 + 2) * 3")]
    [InlineData("1 + (2 * 3)", "1 + 2 * 3")]
    [InlineData("1 - (2 - 3)", "1 - (2 - 3)")]
    [InlineData("(a ? b : c) ? d : e", "(a ? b : c) ? d : e")]
    [InlineData("a ? b : (c ? d : e)", "a ? b : c ? d : e")]
    [InlineData("a ? (b ? c : d) : e", "a ? (b ? c : d) : e")]
    [InlineData("-(5)", "-(5)")]
    [InlineData("-(-5)", "--5")]
    [InlineData("-(5).a", "-5.a")]
    [InlineData("(-5).a", "(-5).a")]
    [InlineData("-(a + b)", "-(a + b)")]
    [InlineData("!(a && b)", "!(a && b)")]
    [InlineData("(-0.0)", "-0.0")]
    [InlineData("-(0.0)", "-(0.0)")]
    [InlineData("(a + b)[0]", "(a + b)[0]")]
    [InlineData("(a || b).c", "(a || b).c")]
    [InlineData("has((a + b).c)", "has((a + b).c)")]
    [InlineData("f(a ? b : c, x => x + 1, (p, q) => p)", "f(a ? b : c, x => x + 1, (p, q) => p)")]
    [InlineData("{'a': [1, 2u, 2.5, b'\\xff', null]}", "{\"a\": [1, 2u, 2.5, b\"\\xff\", null]}")]
    [InlineData("xs.map(x, x > 0, x * 2)", "xs.map(x, x > 0, x * 2)")]
    [InlineData("'\\u0001\\t'", "\"\\u0001\\t\"")]
    [InlineData("1e100", "1e+100")]
    [InlineData("'a'.size()", "\"a\".size()")]
    [InlineData("(a + b).?c[?0]", "(a + b).?c[?0]")]
    [InlineData("a.?`content-type`", "a.?`content-type`")]
    [InlineData("[?a, b, ?c.?d]", "[?a, b, ?c.?d]")]
    [InlineData("{?'a': b, 'c': d}", "{?\"a\": b, \"c\": d}")]
    [InlineData("a.?b.optMap(x, x + 1).optFlatMap(y, y.?z)", "a.?b.optMap(x, x + 1).optFlatMap(y, y.?z)")]
    public void Prints_with_only_the_parentheses_needed(string expression, string printed)
        => Assert.Equal(printed, Spec.Parse(expression).Expression!.ToString());

    [Fact]
    public void Odd_trees_built_in_code_still_print()
    {
        Assert.Equal(string.Empty, Printer.Print(null!));
        Assert.Equal("_+_(1)", new CallExpr(null, Operators.Add, [new ConstantExpr(Value.Of(1L))]).ToString());
        Assert.Equal("a._+_(1, 2)", new CallExpr(new IdentifierExpr("a"), Operators.Add, [new ConstantExpr(Value.Of(1L)), new ConstantExpr(Value.Of(2L))]).ToString());
        Assert.Equal("a._?_:_(1, 2, 3)", new CallExpr(new IdentifierExpr("a"), Operators.Conditional, [new ConstantExpr(Value.Of(1L)), new ConstantExpr(Value.Of(2L)), new ConstantExpr(Value.Of(3L))]).ToString());
        Assert.Equal("a.!_(1)", new CallExpr(new IdentifierExpr("a"), Operators.Not, [new ConstantExpr(Value.Of(1L))]).ToString());
        Assert.Equal("a._[_](1, 2)", new CallExpr(new IdentifierExpr("a"), Operators.Index, [new ConstantExpr(Value.Of(1L)), new ConstantExpr(Value.Of(2L))]).ToString());
        Assert.Equal("-(\"a\")".Replace("(", string.Empty, StringComparison.Ordinal).Replace(")", string.Empty, StringComparison.Ordinal), new CallExpr(null, Operators.Negate, [new ConstantExpr(Value.Of("a"))]).ToString());
        Assert.Equal("[1, NaN, +infinity]", new ListExpr([new ConstantExpr(Value.Of(1L)), new ConstantExpr(Value.Of(double.NaN)), new ConstantExpr(Value.Of(double.PositiveInfinity))]).ToString());
        Assert.Equal("null", new ConstantExpr(null!).ToString());
        Assert.Equal(string.Empty, new IdentifierExpr(null!).ToString());
        Assert.Equal("f()", new CallExpr(null, "f", null!).ToString());
        Assert.Equal("[]", new ListExpr(null!).ToString());
        Assert.Equal("{}", new MapExpr(null!).ToString());
        Assert.Equal("x => 1", new LambdaExpr(["x"], new ConstantExpr(Value.Of(1L))).ToString());
        Assert.Equal(" => 1", new LambdaExpr(null!, new ConstantExpr(Value.Of(1L))).ToString().Replace("()", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void Trees_compare_by_shape_not_position()
    {
        var a = Spec.Parse("a.b + f(1)").Expression!;
        var b = Spec.Parse("  a.b   +   f( 1 )").Expression!;
        Assert.Equal(a, b);
        Assert.True(a.Equals((object)b));
        Assert.False(a.Equals((object)"a"));
        Assert.False(a.Equals(null));
        Assert.NotEqual(a.Span, b.Span);
        Assert.NotEqual(Spec.Parse("a.b").Expression, Spec.Parse("has(a.b)").Expression);
        Assert.NotEqual(Spec.Parse("a.b").Expression, Spec.Parse("a.c").Expression);
        Assert.NotEqual(Spec.Parse("a.b").Expression, Spec.Parse("b.b").Expression);
        Assert.NotEqual(Spec.Parse("f(1)").Expression, Spec.Parse("g(1)").Expression);
        Assert.NotEqual(Spec.Parse("f(1)").Expression, Spec.Parse("a.f(1)").Expression);
        Assert.NotEqual(Spec.Parse("a.f(1)").Expression, Spec.Parse("f(1)").Expression);
        Assert.NotEqual(Spec.Parse("a.f(1)").Expression, Spec.Parse("b.f(1)").Expression);
        Assert.NotEqual(Spec.Parse("f(1)").Expression, Spec.Parse("f(1, 2)").Expression);
        Assert.NotEqual(Spec.Parse("f(1)").Expression, Spec.Parse("f(2)").Expression);
        Assert.NotEqual(Spec.Parse("{1: 2}").Expression, Spec.Parse("{1: 3}").Expression);
        Assert.NotEqual(Spec.Parse("{1: 2}").Expression, Spec.Parse("{2: 2}").Expression);
        Assert.NotEqual(Spec.Parse("{1: 2}").Expression, Spec.Parse("{}").Expression);
        Assert.NotEqual(Spec.Parse("xs.all(x, x)").Expression, Spec.Parse("xs.all(y, y)").Expression);
        Assert.NotEqual(Spec.Parse("xs.all(x, x)").Expression, Spec.Parse("ys.all(x, x)").Expression);
        Assert.NotEqual(Spec.Parse("xs.all(x, x)").Expression, Spec.Parse("xs.exists(x, x)").Expression);
        Assert.NotEqual(Spec.Parse("xs.map(x, x)").Expression, Spec.Parse("xs.filter(x, x)").Expression);
        Assert.NotEqual(Spec.Parse("xs.map(x, x)").Expression, Spec.Parse("xs.map(x, true, x)").Expression);
        Assert.NotEqual(Spec.Parse("f(x => x)").Expression, Spec.Parse("f(y => y)").Expression);
        Assert.NotEqual(Spec.Parse("f(x => x)").Expression, Spec.Parse("f(x => 1)").Expression);
        Assert.NotEqual(Spec.Parse("f(x => x)").Expression, Spec.Parse("f(x)").Expression);
        var loop = (ComprehensionExpr)Spec.Parse("xs.all(x, x)").Expression!;
        Assert.NotEqual(loop, new ComprehensionExpr(loop.Variable, loop.Range, "@other", loop.Initial, loop.Condition, loop.Step, loop.Result, loop.Macro));
        Assert.NotEqual(loop, new ComprehensionExpr(loop.Variable, loop.Range, loop.Accumulator, loop.Range, loop.Condition, loop.Step, loop.Result, loop.Macro));
        Assert.NotEqual(loop, new ComprehensionExpr(loop.Variable, loop.Range, loop.Accumulator, loop.Initial, loop.Range, loop.Step, loop.Result, loop.Macro));
        Assert.NotEqual(loop, new ComprehensionExpr(loop.Variable, loop.Range, loop.Accumulator, loop.Initial, loop.Condition, loop.Range, loop.Result, loop.Macro));
        Assert.NotEqual(loop, new ComprehensionExpr(loop.Variable, loop.Range, loop.Accumulator, loop.Initial, loop.Condition, loop.Step, loop.Range, loop.Macro));
        Assert.NotEqual(loop, new ComprehensionExpr(loop.Variable, loop.Range, loop.Accumulator, loop.Initial, loop.Condition, loop.Step, loop.Result, new CallExpr(null, "f", [])));
        Assert.Equal(string.Empty, new ComprehensionExpr(null!, loop.Range, null!, loop.Initial, loop.Condition, loop.Step, loop.Result, loop.Macro).Variable + new ComprehensionExpr(null!, loop.Range, null!, loop.Initial, loop.Condition, loop.Step, loop.Result, loop.Macro).Accumulator);
        _ = Assert.Throws<ArgumentNullException>(() => new SelectExpr(new IdentifierExpr("a"), null!));
        Assert.Equal(string.Empty, new CallExpr(null, null!, []).Function);
        Assert.Equal(new Span(1, 4), Span.Cover(new Span(1, 2), new Span(3, 4)));
        Assert.Equal(3, new Span(1, 4).Length);
        Assert.Equal(new LambdaExpr(["x"], new ConstantExpr(Value.True)).GetHashCode(), new LambdaExpr(["x"], new ConstantExpr(Value.True)).GetHashCode());
        Assert.Equal("map(dyn, int)", ExprType.MapOf(null!, ExprType.Int).ToString());
        Assert.False(ExprType.Int.Equals((object)"int"));
    }

    [Fact]
    public void A_tree_keeps_its_own_copy_of_what_it_was_built_from()
    {
        var one = new ConstantExpr(Value.Of(1L));
        var two = new ConstantExpr(Value.Of(2L));
        List<Expr> arguments = [one];
        List<Expr> elements = [one];
        List<MapEntry> entries = [new(one, one)];
        List<string> parameters = ["x"];
        var call = new CallExpr(null, "f", arguments);
        var list = new ListExpr(elements);
        var map = new MapExpr(entries);
        var lambda = new LambdaExpr(parameters, one);
        arguments[0] = two;
        elements.Add(two);
        entries.Clear();
        parameters[0] = "y";
        Assert.Equal("f(1) [1] {1: 1} x => 1", $"{call} {list} {map} {lambda}");
        Assert.All<object>(
            [call.Arguments, list.Elements, map.Entries, lambda.Parameters],
            static items => Assert.True(items is not System.Collections.IList { IsReadOnly: false }));
    }

    [Fact]
    public void Trees_that_differ_in_content_hash_apart()
    {
        static int Hash(string expression) => Spec.Parse(expression).Expression!.GetHashCode();
        Assert.NotEqual(Hash("f(1)"), Hash("f(2)"));
        Assert.NotEqual(Hash("[1]"), Hash("[2]"));
        Assert.NotEqual(Hash("{1: 2}"), Hash("{1: 3}"));
        Assert.NotEqual(Hash("{1: 2}"), Hash("{3: 2}"));
        Assert.NotEqual(Hash("f(x => 1)"), Hash("f(y => 1)"));
        Assert.Equal(Hash("{1: [2]}"), Hash(" { 1 : [ 2 ] } "));
    }
}
