using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// The spec surface's named call arguments, <c>NewPet(name: "Rex")</c>, which strict CEL refuses (PM0409): positional arguments first, then named ones, each name once. The
/// checker binds a name to the overload's parameter of that name, as C# does.
/// </summary>
public sealed class Arguments
{
    private static readonly Shape Pets = Shape.Empty
        .WithVariable("pets", ExprType.ListOf(ExprType.String))
        .WithFunction(new FunctionOverload("NewPet", null, [ExprType.String, ExprType.Int], ExprType.String) { ParameterNames = ["name", "age"] })
        .WithFunction(new FunctionOverload("Add", ExprType.ListOf(ExprType.String), [ExprType.String], ExprType.Bool) { ParameterNames = ["pet"] })
        .WithFunction(new FunctionOverload("Pick", null, [ExprType.Int], ExprType.Int));

    [Theory]
    [InlineData("NewPet(name: \"Rex\")", "(NewPet name:\"Rex\")")]
    [InlineData("NewPet(\"Rex\", age: 3)", "(NewPet \"Rex\" age:3)")]
    [InlineData("NewPet(age: 3, name: \"Rex\",)", "(NewPet age:3 name:\"Rex\")")]
    [InlineData("pets.Add(pet: \"Rex\")", "(pets.Add pet:\"Rex\")")]
    [InlineData("Map(over: xs, by: x => x + 1)", "(Map over:xs by:(=> (x) (_+_ x 1)))")]
    [InlineData("f(a: b ? c : d)", "(f a:(_?_:_ b c d))")]
    [InlineData("f(if: 1)", "(f if:1)")]
    [InlineData("f(a ? b : c)", "(f (_?_:_ a b c))")]
    public void Follow_the_positional_ones(string expression, string tree) => Assert.Equal(tree, SpecScenario.Tree(expression));

    [Theory]
    [InlineData("NewPet(name: \"Rex\")", "NewPet(name: \"Rex\")")]
    [InlineData("NewPet( \"Rex\" , age :3 )", "NewPet(\"Rex\", age: 3)")]
    [InlineData("pets.Add(pet: 'Rex')", "pets.Add(pet: \"Rex\")")]
    [InlineData("f(by: x => x)", "f(by: x => x)")]
    public void Print_back_with_their_names(string expression, string printed)
    {
        var tree = Spec.Parse(expression).Expression!;
        Assert.Equal(printed, tree.ToString());
        Assert.Equal(tree, Spec.Parse(printed).Expression);
    }

    [Theory]
    [InlineData("f(a: 1, 2)", "PM0403 a positional argument can't follow the named argument 'a'; name it too, or move it before 'a'")]
    [InlineData("f(a: 1, b: 2, x => x)", "PM0403 a positional argument can't follow the named argument 'b'; name it too, or move it before 'b'")]
    [InlineData("f(a: 1, a: 2)", "PM0404 the call names the argument 'a' twice; pass each argument once")]
    [InlineData("f(a: 1, b: 2, a: 3)", "PM0404 the call names the argument 'a' twice; pass each argument once")]
    [InlineData("f(a: )", "PM0103 expected a value after ':', but found ')'")]
    [InlineData("f(a:", "PM0103 expected a value after ':', but the expression ended")]
    [InlineData("xs.all(x, by: x)", "PM0401 all() takes a variable name and a condition, as in xs.all(x, x > 0), or two names and a condition, as in m.all(k, v, v > 0)")]
    [InlineData("xs.map(x, by: x)", "PM0401 map() takes a variable name and a transform, as in xs.map(x, x * 2), or a name, a filter and a transform")]
    [InlineData("has(field: a.b)", "PM0402 has() takes a field selection, as in has(order.discount)")]
    public void Are_refused_out_of_order_twice_or_on_a_macro(string expression, string diagnostic) => SpecScenario.Refused(expression, diagnostic);

    [Fact]
    public void A_refusal_points_at_the_argument_at_fault()
    {
        Assert.Equal(new Position(1, 9), Spec.Parse("f(a: 1, 2)").Diagnostics[0].Position);
        Assert.Equal(new Position(1, 9), Spec.Parse("f(a: 1, a: 2)").Diagnostics[0].Position);
    }

    [Theory]
    [InlineData("NewPet(name: \"Rex\", age: 3)")]
    [InlineData("NewPet(age: 3, name: \"Rex\")")]
    [InlineData("NewPet(\"Rex\", age: 3)")]
    [InlineData("NewPet(\"Rex\", 3)")]
    public void Bind_by_parameter_name(string expression)
    {
        var result = Checker.Check(Spec.Parse(expression), Pets);
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal(ExprType.String, result.Type);
        Assert.Equal(ExprType.Bool, Checker.Check(Spec.Parse("pets.Add(pet: \"Rex\")"), Pets).Type);
    }

    [Theory]
    [InlineData("NewPet(age: \"Rex\", name: 3)", "PM0204 NewPet() can't take (age: a string, name: an int); it takes (name: a string, age: an int)")]
    [InlineData("NewPet(name: \"Rex\")", "PM0204 NewPet() can't take name: a string; it takes (name: a string, age: an int)")]
    [InlineData("NewPet(\"Rex\", name: \"Rex\")", "PM0204 NewPet() can't take (a string, name: a string); it takes (name: a string, age: an int)")]
    [InlineData("NewPet(\"Rex\", colour: 3)", "PM0204 NewPet() can't take (a string, colour: an int); it takes (name: a string, age: an int)")]
    [InlineData("Pick(n: 1)", "PM0204 Pick() can't take n: an int; it takes an int")]
    [InlineData("size(of: 'a')", "PM0204 size() can't take of: a string; it takes a string, bytes, a list or a map")]
    public void Are_refused_when_no_parameter_has_the_name(string expression, string diagnostic) => SpecScenario.Rejected(expression, diagnostic, Pets);

    [Fact]
    public void Names_are_part_of_a_tree()
    {
        var one = new ConstantExpr(Value.Of(1L));
        var named = new CallExpr(null, "f", [one, one], names: ["b"]);
        Assert.Equal("f(1, b: 1)", named.ToString());
        Assert.Equal(["b"], named.Names);
        Assert.Empty(new CallExpr(null, "f", [one]).Names);
        Assert.NotEqual<Expr>(named, new CallExpr(null, "f", [one, one]));
        Assert.NotEqual<Expr>(named, new CallExpr(null, "f", [one, one], names: ["c"]));
        Assert.NotEqual(named.GetHashCode(), new CallExpr(null, "f", [one, one], names: ["c"]).GetHashCode());
        Assert.Equal(["c"], new CallExpr(null, "f", [one], names: ["a", "b", "c"]).Names);
        Assert.Equal([string.Empty], new CallExpr(null, "f", [one], names: [null!]).Names);
        Assert.Equal("_+_(1, b: 1)", new CallExpr(null, Operators.Add, [one, one], names: ["b"]).ToString());
        Assert.Equal("-_(a: 1)", new CallExpr(null, Operators.Negate, [one], names: ["a"]).ToString());
        Assert.Equal("_+_(1, b: 1).x", new SelectExpr(new CallExpr(null, Operators.Add, [one, one], names: ["b"]), "x").ToString());
        Assert.Equal(["x"], new FunctionOverload("f", null, [ExprType.Int], ExprType.Int) { ParameterNames = ["x"] }.ParameterNames);
        Assert.Empty(new FunctionOverload("f", null, [ExprType.Int], ExprType.Int).ParameterNames);
        Assert.Empty(new FunctionOverload("f", null, [ExprType.Int], ExprType.Int) { ParameterNames = null! }.ParameterNames);
        Assert.Equal("f(x: int) -> int", new FunctionOverload("f", null, [ExprType.Int], ExprType.Int) { ParameterNames = ["x"] }.ToString());
    }

    [Fact]
    public void The_interpreter_has_no_named_functions_yet()
        => Assert.Equal("error(PM0313 there is no function 'size')", SpecScenario.Runs("size(of: 'a')").ToString());

    [Fact]
    public void An_operator_built_in_code_with_names_is_a_plain_function_call()
    {
        var one = new ConstantExpr(Value.Of(1L));
        var yes = new ConstantExpr(Value.True);
        CallExpr[] calls =
        [
            new(null, Operators.And, [yes, yes], names: ["b"]), new(null, Operators.Not, [yes], names: ["a"]),
            new(null, Operators.Conditional, [yes, one, one], names: ["c"]), new(null, Operators.Equal, [one, one], names: ["b"]),
        ];
        Assert.All(calls, static c => Assert.Equal(
            $"PM0203 there is no function '{c.Function}'",
            Assert.Single(Checker.Check(c, new Source(string.Empty), Shape.Empty).Diagnostics).ToString()));
        Assert.Equal(
            "PM0204 _+_() can't take (an int, b: an int); it takes (an int, an int), (a uint, a uint), (a double, a double), (a string, a string), (bytes, bytes), (a list, a list), (a timestamp, a duration), (a duration, a timestamp) or (a duration, a duration)",
            Checker.Check(new CallExpr(null, Operators.Add, [one, one], names: ["b"]), new Source(string.Empty), Shape.Empty).Diagnostics[0].ToString());
        Assert.All(calls, static c => Assert.Equal(
            $"error(PM0313 there is no function '{c.Function}')",
            Evaluation.Evaluator.Evaluate(c, new Dictionary<string, Value>()).ToString()));
    }
}
