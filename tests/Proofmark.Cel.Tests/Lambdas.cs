using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary><c>x => x + 1</c> and <c>(a, b) => a + b</c> appear only as call arguments.</summary>
public sealed class Lambdas
{
    [Theory]
    [InlineData("Map(x => x + 1)", "(Map (=> (x) (_+_ x 1)))")]
    [InlineData("o.Map(x => x + 1)", "(o.Map (=> (x) (_+_ x 1)))")]
    [InlineData("Fold(0, (a, b) => a + b)", "(Fold 0 (=> (a b) (_+_ a b)))")]
    [InlineData("f((a) => a)", "(f (=> (a) a))")]
    [InlineData("f(x => g(y => x))", "(f (=> (x) (g (=> (y) x))))")]
    [InlineData("f(x => x ? 1 : 2)", "(f (=> (x) (_?_:_ x 1 2)))")]
    [InlineData("f((a), b)", "(f a b)")]
    [InlineData("f((a, b))", "(f (f))")]
    public void Are_call_arguments(string expression, string tree)
    {
        if (expression == "f((a, b))")
        {
            Scenario.Refused(expression, "PM0105 expected ')', but found ','");
            return;
        }

        Assert.Equal(tree, Scenario.Tree(expression));
    }

    [Fact]
    public void A_lambda_is_typed_by_the_function_parameter_it_fits()
    {
        var shape = Shape.Empty
            .WithVariable("xs", ExprType.ListOf(ExprType.Int))
            .WithFunction(new FunctionOverload("Select", ExprType.ListOf(ExprType.ParameterOf("T")), [ExprType.FunctionOf(ExprType.ParameterOf("R"), ExprType.ParameterOf("T"))], ExprType.ListOf(ExprType.ParameterOf("R"))));
        var result = Checker.Check(Parser.Parse("xs.Select(x => x > 1)"), shape);
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal("list(bool)", result.Type.ToString());
    }

    [Fact]
    public void A_lambda_body_that_does_not_check_reports_once_through_no_overload()
    {
        var shape = Shape.Empty.WithFunction(new FunctionOverload("Apply", null, [ExprType.FunctionOf(ExprType.Int, ExprType.Int)], ExprType.Int));
        Scenario.Rejected("Apply(x => x + 'a')", "PM0204 Apply() can't take a lambda; it takes a function", shape);
        Scenario.Rejected("Apply((a, b) => a)", "PM0204 Apply() can't take a lambda; it takes a function", shape);
        Scenario.Rejected("Apply(x => x == 1)", "PM0204 Apply() can't take a lambda; it takes a function", shape);
        Assert.True(Checker.Check(Parser.Parse("Apply(x => x + 1)"), shape).Succeeded);
    }

    [Fact]
    public void A_lambda_where_no_function_is_expected_is_refused()
    {
        Scenario.Rejected("size(x => x)", "PM0204 size() can't take a lambda; it takes a string, bytes, a list or a map");
        Scenario.Rejected("f(x => x)", "PM0203 there is no function 'f'");
    }

    [Fact]
    public void A_lambda_built_outside_a_call_is_refused_by_the_checker()
    {
        var lambda = new LambdaExpr(["x"], new IdentifierExpr("x"));
        Assert.Equal("PM0407 a lambda can only be an argument to a call", Checker.Check(lambda, new Source("x => x"), Shape.Empty).Diagnostics[0].ToString());
        Assert.Equal("x => x", lambda.ToString());
        Assert.Equal("(a, b) => a", new LambdaExpr(["a", "b"], new IdentifierExpr("a")).ToString());
    }

    [Fact]
    public void The_interpreter_has_no_function_values_yet()
    {
        Assert.Equal("error(PM0313 there is no function 'f')", Scenario.Runs("f(x => x)").ToString());
        Assert.Equal("error(PM0313 there is no function '=>')", Evaluation.Evaluator.Evaluate(new LambdaExpr(["x"], new ConstantExpr(Values.Value.True)), new Dictionary<string, Values.Value>()).ToString());
    }

    [Fact]
    public void A_parameter_bound_only_by_a_lambda_takes_the_lambda_body_type()
    {
        var shape = Shape.Empty
            .WithFunction(new FunctionOverload("Each", null, [ExprType.FunctionOf(ExprType.ParameterOf("T"), ExprType.ParameterOf("T"))], ExprType.ParameterOf("T")))
            .WithFunction(new FunctionOverload("Make", null, [], ExprType.ParameterOf("T")));
        Assert.Equal(ExprType.Int, Checker.Check(Parser.Parse("Each(x => 1)"), shape).Type);
        Assert.Equal(ExprType.Int, Checker.Check(Parser.Parse("Each(x => Each(y => 1))"), shape).Type);
        Assert.Equal(ExprType.Dyn, Checker.Check(Parser.Parse("Make()"), shape).Type);
        Assert.Equal(Parser.Parse("Each(x => 1)").Expression!.GetHashCode(), Parser.Parse("Each( x  =>  1 )").Expression!.GetHashCode());
    }
}
