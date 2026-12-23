using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

public sealed class CallDispatch
{
    private static readonly IReadOnlyDictionary<string, Value> None = new Dictionary<string, Value>(StringComparer.Ordinal);

    private static ConstantExpr C(Value value) => new(value);

    private static Value Run(Expr expression) => Evaluator.Evaluate(expression, None);

    [Fact]
    public void General_calls_with_more_than_two_arguments_report_no_function()
    {
        var one = Value.Of(1L);
        foreach (var function in new[] { Operators.Equal, Operators.NotEqual, Operators.In, Operators.Index, Operators.OptionalIndex })
        {
            var call = new CallExpr(null, function, [C(one), C(one), C(one)]);
            Assert.Equal($"error(PM0313 there is no function '{function}')", Run(call).ToString());
        }

        Assert.Equal(
            $"error(PM0313 there is no function '{Operators.In}')",
            Run(new CallExpr(null, Operators.In, [C(one), C(Value.List(one)), C(one)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'matches')", Run(new CallExpr(null, "matches", [C(one), C(one), C(one)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'type')", Run(new CallExpr(null, "type", [C(one), C(one), C(one)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'int')", Run(new CallExpr(null, "int", [C(one), C(one), C(one)])).ToString());
    }

    [Fact]
    public void Size_with_extra_arguments_charges_only_when_a_string_is_present()
    {
        var one = Value.Of(1L);
        var text = Value.Of("a");
        Assert.Equal("error(PM0313 there is no function 'size')", Run(new CallExpr(null, "size", [C(one), C(one), C(one)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'size')", Run(new CallExpr(null, "size", [C(text), C(one), C(one)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'size')", Run(new CallExpr(C(text), "size", [C(one), C(one), C(one)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'size')", Run(new CallExpr(null, "size", [C(one), C(one)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'size')", Run(new CallExpr(C(text), "size", [C(one), C(one)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'size')", Run(new CallExpr(null, "size", [C(text), C(one)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'size')", Run(new CallExpr(null, "size", [C(one), C(text)])).ToString());
    }

    [Fact]
    public void Errors_in_extra_or_single_arguments_are_returned_in_operand_order()
    {
        var one = Value.Of(1L);
        var error = Value.Error("x", "y");
        Assert.Equal("error(x y)", Run(new CallExpr(C(error), "foo", [C(one), C(one)])).ToString());
        Assert.Equal("error(x y)", Run(new CallExpr(null, "foo", [C(error), C(one)])).ToString());
        Assert.Equal("error(x y)", Run(new CallExpr(null, "foo", [C(one), C(error)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'foo')", Run(new CallExpr(null, "foo", [C(one), C(one)])).ToString());
        Assert.Equal("error(x y)", Run(new CallExpr(C(error), "foo", [C(one)])).ToString());
        Assert.Equal("error(x y)", Run(new CallExpr(null, "foo", [C(error)])).ToString());
        Assert.Equal("error(x y)", Run(new CallExpr(C(error), "foo", [])).ToString());
        Assert.Equal("error(x y)", Run(new CallExpr(C(error), "getHours", [C(one), C(one), C(one)])).ToString());
        Assert.Equal("error(x y)", Run(new CallExpr(null, "getHours", [C(error), C(one), C(one)])).ToString());
        Assert.Equal("error(x y)", Run(new CallExpr(null, "getHours", [C(one), C(error), C(one)])).ToString());
        Assert.Equal("error(PM0313 there is no function 'getHours')", Run(new CallExpr(null, "getHours", [C(one), C(one), C(one)])).ToString());
    }

    [Fact]
    public void Single_operand_operators_with_the_wrong_arity_report_no_function()
    {
        foreach (var function in new[] { Operators.Equal, Operators.NotEqual, Operators.In, Operators.Index, Operators.OptionalIndex })
        {
            Assert.Equal($"error(PM0313 there is no function '{function}')", Run(new CallExpr(null, function, [C(Value.Of(1L))])).ToString());
            Assert.Equal($"error(PM0313 there is no function '{function}')", Run(new CallExpr(null, function, [])).ToString());
        }
    }

    [Fact]
    public void Or_and_orValue_errors_pass_before_fallbacks()
    {
        var error = Value.Error("x", "y");
        Assert.Equal("error(x y)", Run(new CallExpr(C(error), "or", [C(Value.OptionalNone)])).ToString());
        Assert.Equal("error(x y)", Run(new CallExpr(C(error), "orValue", [C(Value.Of(1L))])).ToString());
    }
}
