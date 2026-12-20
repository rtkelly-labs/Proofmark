using CsCheck;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;
using Ops = Proofmark.Values.ValueOperations;

namespace Proofmark.Cel.Tests;

/// <summary><c>&amp;&amp;</c> and <c>||</c> absorb runtime errors in either order (a law); check errors are never absorbed.</summary>
public sealed class Logic
{
    private static readonly Gen<Value> Operands = Gen.OneOf<Value>(
        Gen.Bool.Select(Value.Of),
        Gen.Long.Select(Value.Of),
        Gen.Const<Value>(Value.Error("PM0302", "1 / 0 divides by zero")),
        Gen.Const(Value.Null));

    [Fact]
    public void False_absorbs_anything_in_either_order_under_and() => Gen.Select(Operands, Operands).Sample((a, b) =>
    {
        var either = a.Equals(Value.False) || b.Equals(Value.False);
        Assert.Equal(either, Ops.And(a, b).Equals(Value.False));
        Assert.Equal(Ops.And(a, b) is BoolValue, Ops.And(b, a) is BoolValue);
        if (either)
        {
            Assert.Equal(Value.False, Ops.And(b, a));
        }
    });

    [Fact]
    public void True_absorbs_anything_in_either_order_under_or() => Gen.Select(Operands, Operands).Sample((a, b) =>
    {
        var either = a.Equals(Value.True) || b.Equals(Value.True);
        Assert.Equal(either, Ops.Or(a, b).Equals(Value.True));
        if (either)
        {
            Assert.Equal(Value.True, Ops.Or(b, a));
        }
    });

    [Theory]
    [InlineData("false && (1 / 0 > 0)", "false")]
    [InlineData("(1 / 0 > 0) && false", "false")]
    [InlineData("true && (1 / 0 > 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1 / 0 > 0) && true", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("true || (1 / 0 > 0)", "true")]
    [InlineData("(1 / 0 > 0) || true", "true")]
    [InlineData("false || (1 / 0 > 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1 / 0 > 0) || false", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("(1 / 0 > 0) || (2 / 0 > 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("true && true", "true")]
    [InlineData("false || false", "false")]
    [InlineData("1 && false", "false")]
    [InlineData("1 && true", "error(PM0305 '&&' needs bools, but got an int)")]
    [InlineData("true || 'a'", "true")]
    [InlineData("false || 'a'", "error(PM0305 '||' needs bools, but got a string)")]
    [InlineData("!true", "false")]
    [InlineData("!(1 / 0 > 0)", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("!1", "error(PM0305 '!' needs a bool, but got an int)")]
    [InlineData("true ? 1 : 1 / 0", "1")]
    [InlineData("false ? 1 / 0 : 2", "2")]
    [InlineData("(1 / 0 > 0) ? 1 : 2", "error(PM0302 1 / 0 divides by zero)")]
    [InlineData("1 ? 1 : 2", "error(PM0305 '?' needs a bool condition, but got an int)")]
    public void Absorbs_runtime_errors_in_either_order(string expression, string value)
        => Assert.Equal(value, Scenario.Runs(expression).ToString());

    [Theory]
    [InlineData("false && x", "PM0201 'x' isn't declared; nothing is declared here")]
    [InlineData("x || true", "PM0201 'x' isn't declared; nothing is declared here")]
    [InlineData("false && 1 + 'a'", "PM0202 '+' can't add an int and a string; convert one with int() or string()")]
    public void Check_errors_are_never_absorbed(string expression, string diagnostic) => Scenario.Rejected(expression, diagnostic);

    [Fact]
    public void The_operations_match_the_interpreted_operators() => Gen.Select(Operands, Operands).Sample((a, b) =>
    {
        var bindings = new Dictionary<string, Value> { ["a"] = a, ["b"] = b };
        Assert.Equal(Ops.And(a, b), Evaluation.Evaluator.Evaluate(Parser.Parse("a && b").Expression!, bindings));
        Assert.Equal(Ops.Or(a, b), Evaluation.Evaluator.Evaluate(Parser.Parse("a || b").Expression!, bindings));
    });

    [Fact]
    public void The_macro_operations_match_the_interpreted_macros() => Gen.Select(Operands.List[0, 5], Operands).Sample((items, extra) =>
    {
        var bindings = new Dictionary<string, Value> { ["xs"] = new ListValue([.. items.Where(i => i is not ErrorValue)]), ["e"] = extra };
        var list = bindings["xs"];
        Value Run(string text) => Evaluation.Evaluator.Evaluate(Parser.Parse(text).Expression!, bindings);
        Value Predicate(Value x) => Ops.Or(Ops.Equal(x, Value.True), Ops.Equal(x, extra));
        Assert.Equal(Ops.All(list, Predicate), Run("xs.all(x, x == true || x == e)"));
        Assert.Equal(Ops.Exists(list, Predicate), Run("xs.exists(x, x == true || x == e)"));
        Assert.Equal(Ops.ExistsOne(list, Predicate), Run("xs.exists_one(x, x == true || x == e)"));
        Assert.Equal(Ops.Filter(list, Predicate), Run("xs.filter(x, x == true || x == e)"));
        Assert.Equal(Ops.Map(list, x => Ops.Add(x, extra)), Run("xs.map(x, x + e)"));
        Assert.Equal(Ops.Map(list, Predicate, x => Ops.Size(Value.List(x))), Run("xs.map(x, x == true || x == e, size([x]))"));
    });

    [Fact]
    public void Operators_built_in_code_with_a_receiver_or_the_wrong_arity_are_plain_function_calls_when_run()
    {
        static ConstantExpr C(Value v) => new(v);
        static string Run(Expr e) => Evaluation.Evaluator.Evaluate(e, new Dictionary<string, Value>()).ToString();
        Assert.Equal("error(PM0313 there is no function '_&&_')", Run(new CallExpr(C(Value.False), Operators.And, [C(Value.False), C(Value.True)])));
        Assert.Equal("error(PM0313 there is no function '_&&_')", Run(new CallExpr(null, Operators.And, [C(Value.False)])));
        Assert.Equal("error(PM0313 there is no function '_||_')", Run(new CallExpr(C(Value.True), Operators.Or, [C(Value.True), C(Value.False)])));
        Assert.Equal("error(PM0313 there is no function '_||_')", Run(new CallExpr(null, Operators.Or, [C(Value.True)])));
        Assert.Equal("error(PM0313 there is no function '_?_:_')", Run(new CallExpr(C(Value.True), Operators.Conditional, [C(Value.True), C(Value.True), C(Value.False)])));
        Assert.Equal("error(PM0313 there is no function '_?_:_')", Run(new CallExpr(null, Operators.Conditional, [C(Value.True), C(Value.True)])));
    }
}
