using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// The spec surface's lambdas: <c>x => x + 1</c>, <c>(a, b) => a + b</c> and <c>() => Ok</c> appear as call arguments,
/// and as a definition's value through <see cref="Spec.ParseDefinitionValue"/>; nowhere else. Strict CEL refuses them
/// all (PM0410, in ParseErrors and ExpressionModes).
/// </summary>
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
    [InlineData("f(() => Ok)", "(f (=> () Ok))")]
    [InlineData("f(() => g(() => 1), x)", "(f (=> () (g (=> () 1))) x)")]
    [InlineData("f(()=>1)", "(f (=> () 1))")]
    public void Are_call_arguments(string expression, string tree)
    {
        if (expression == "f((a, b))")
        {
            SpecScenario.Refused(expression, "PM0105 expected ')', but found ','");
            return;
        }

        Assert.Equal(tree, SpecScenario.Tree(expression));
    }

    [Theory]
    [InlineData("() => 1", "PM0407 a lambda can only be an argument to a call or the value of a definition")]
    [InlineData("x => x", "PM0407 a lambda can only be an argument to a call or the value of a definition")]
    [InlineData("f(() => )", "PM0103 expected a value after '=>', but found ')'")]
    [InlineData("f(() 1)", "PM0103 expected a value after '(', but found ')'")]
    [InlineData("f(())", "PM0103 expected a value after '(', but found ')'")]
    [InlineData("f(x => y => x)", "PM0407 a lambda can only be an argument to a call or the value of a definition")]
    [InlineData("(a, b) => a", "PM0407 a lambda can only be an argument to a call or the value of a definition")]
    [InlineData("[x => x]", "PM0407 a lambda can only be an argument to a call or the value of a definition")]
    [InlineData("f((a, a) => a)", "PM0408 the lambda names 'a' twice; give each parameter its own name")]
    [InlineData("xs.map(x => x * 2)", "PM0401 map() takes a variable name and a transform, as in xs.map(x, x * 2), or a name, a filter and a transform")]
    public void Are_refused_anywhere_else(string expression, string diagnostic) => SpecScenario.Refused(expression, diagnostic);

    [Theory]
    [InlineData("x => x + 1", "(=> (x) (_+_ x 1))")]
    [InlineData("(a, b) => a + b", "(=> (a b) (_+_ a b))")]
    [InlineData("() => Ok", "(=> () Ok)")]
    [InlineData("Ok(1)", "(Ok 1)")]
    [InlineData("(1 + 2)", "(_+_ 1 2)")]
    public void A_definition_value_may_be_a_lambda(string value, string tree)
    {
        var parsed = Spec.ParseDefinitionValue(new Source(value, 3, 6));
        Assert.True(parsed.Succeeded, string.Join("\n", parsed.Diagnostics));
        Assert.Equal(tree, SpecScenario.Prefix(parsed.Expression!));
        Assert.Equal(value, parsed.Source.Text);
    }

    [Theory]
    [InlineData("x => ", "PM0103 expected a value after '=>', but the expression ended")]
    [InlineData("x => 1 2", "PM0105 expected the end of the expression, but found '2'")]
    [InlineData("1 + (x => x)", "PM0407 a lambda can only be an argument to a call or the value of a definition")]
    [InlineData("'a", "PM0102 the string starting at 3:6 is never closed; expected '")]
    public void A_definition_value_is_refused_as_an_expression_is(string value, string diagnostic)
        => Assert.Equal(diagnostic, Spec.ParseDefinitionValue(new Source(value, 3, 6)).Diagnostics[0].ToString());

    [Fact]
    public void A_lambda_definition_value_is_checked_where_it_is_used_not_alone()
        => Assert.Equal(
            "PM0407 a lambda can only be an argument to a call or the value of a definition",
            Checker.Check(Spec.ParseDefinitionValue(new Source("x => x + 1")), Shape.Empty).Diagnostics[0].ToString());

    [Fact]
    public void A_null_definition_value_parses_as_empty()
        => Assert.Equal("PM0103", Spec.ParseDefinitionValue(null!).Diagnostics[0].Code);

    [Fact]
    public void A_zero_argument_lambda_fits_a_function_of_no_parameters()
    {
        var shape = Shape.Empty.WithFunction(new FunctionOverload("Later", null, [ExprType.FunctionOf(ExprType.Int)], ExprType.Int));
        Assert.Equal(ExprType.Int, Checker.Check(Spec.Parse("Later(() => 1)"), shape).Type);
        SpecScenario.Rejected("Later(x => 1)", "PM0204 Later() can't take a lambda; it takes a function", shape);
        Assert.Equal("() => 1", new LambdaExpr([], new ConstantExpr(Values.Value.Of(1L))).ToString());
    }

    [Fact]
    public void A_lambda_is_typed_by_the_function_parameter_it_fits()
    {
        var shape = Shape.Empty
            .WithVariable("xs", ExprType.ListOf(ExprType.Int))
            .WithFunction(new FunctionOverload("Select", ExprType.ListOf(ExprType.ParameterOf("T")), [ExprType.FunctionOf(ExprType.ParameterOf("R"), ExprType.ParameterOf("T"))], ExprType.ListOf(ExprType.ParameterOf("R"))));
        var result = Checker.Check(Spec.Parse("xs.Select(x => x > 1)"), shape);
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal("list(bool)", result.Type.ToString());
        SpecScenario.Rejected("xs.Select(x => x + 'a')", "PM0204 Select() on a list of ints can't take a lambda; it takes a function", shape);
    }

    [Fact]
    public void A_lambda_body_that_does_not_check_reports_once_through_no_overload()
    {
        var shape = Shape.Empty.WithFunction(new FunctionOverload("Apply", null, [ExprType.FunctionOf(ExprType.Int, ExprType.Int)], ExprType.Int));
        SpecScenario.Rejected("Apply(x => x + 'a')", "PM0204 Apply() can't take a lambda; it takes a function", shape);
        SpecScenario.Rejected("Apply((a, b) => a)", "PM0204 Apply() can't take a lambda; it takes a function", shape);
        SpecScenario.Rejected("Apply(x => x == 1)", "PM0204 Apply() can't take a lambda; it takes a function", shape);
        SpecScenario.Rejected("Apply(x => size(x))", "PM0204 Apply() can't take a lambda; it takes a function", shape);
        SpecScenario.Rejected("Apply(x => x + 1) + x", "PM0201 'x' isn't declared; nothing is declared here", shape);
        SpecScenario.Rejected("Apply(1, x => x)", "PM0204 Apply() can't take (an int, a lambda); it takes a function", shape);
        Assert.Equal(
            ["PM0201 'y' isn't declared; nothing is declared here", "PM0204 Apply() can't take a lambda; it takes a function"],
            Checker.Check(Spec.Parse("[y, Apply(x => x + 'a')]"), shape).Diagnostics.Select(d => d.ToString()));
        Assert.True(Checker.Check(Spec.Parse("Apply(x => x + 1)"), shape).Succeeded);
    }

    [Fact]
    public void A_lambda_where_no_function_is_expected_is_refused()
    {
        SpecScenario.Rejected("size(x => x)", "PM0204 size() can't take a lambda; it takes a string, bytes, a list or a map");
        SpecScenario.Rejected("f(x => x)", "PM0203 there is no function 'f'");
    }

    [Fact]
    public void A_lambda_built_outside_a_call_is_refused_by_the_checker()
    {
        var lambda = new LambdaExpr(["x"], new IdentifierExpr("x"));
        Assert.Equal("PM0407 a lambda can only be an argument to a call or the value of a definition", Checker.Check(lambda, new Source("x => x"), Shape.Empty).Diagnostics[0].ToString());
        Assert.Equal("x => x", lambda.ToString());
        Assert.Equal("(a, b) => a", new LambdaExpr(["a", "b"], new IdentifierExpr("a")).ToString());
    }

    [Fact]
    public void The_interpreter_has_no_function_values_yet()
    {
        Assert.Equal("error(PM0313 there is no function 'f')", SpecScenario.Runs("f(x => x)").ToString());
        Assert.Equal("error(PM0313 there is no function '=>')", Evaluation.Evaluator.Evaluate(new LambdaExpr(["x"], new ConstantExpr(Values.Value.True)), new Dictionary<string, Values.Value>()).ToString());
    }

    [Fact]
    public void A_parameter_bound_only_by_a_lambda_takes_the_lambda_body_type()
    {
        var shape = Shape.Empty
            .WithFunction(new FunctionOverload("Each", null, [ExprType.FunctionOf(ExprType.ParameterOf("T"), ExprType.ParameterOf("T"))], ExprType.ParameterOf("T")))
            .WithFunction(new FunctionOverload("Make", null, [], ExprType.ParameterOf("T")));
        Assert.Equal(ExprType.Int, Checker.Check(Spec.Parse("Each(x => 1)"), shape).Type);
        Assert.Equal(ExprType.Int, Checker.Check(Spec.Parse("Each(x => x + 1)"), shape).Type);
        Assert.Equal(ExprType.Int, Checker.Check(Spec.Parse("Each(x => Each(y => 1))"), shape).Type);
        Assert.Equal(ExprType.Dyn, Checker.Check(Spec.Parse("Make()"), shape).Type);
        Assert.Equal(Spec.Parse("Each(x => 1)").Expression!.GetHashCode(), Spec.Parse("Each( x  =>  1 )").Expression!.GetHashCode());
    }

    [Fact]
    public void Nested_lambdas_are_bounded_as_brackets_are()
        => Assert.Equal("PM0109", Spec.Parse(string.Concat(Enumerable.Repeat("f(x => ", 300)) + "1").Diagnostics[0].Code);

    [Fact]
    public void Speculative_lambda_overloads_share_one_work_limit()
    {
        var shape = Shape.Empty
            .WithFunction(new FunctionOverload("f", null, [ExprType.FunctionOf(ExprType.Int, ExprType.Int)], ExprType.Int))
            .WithFunction(new FunctionOverload("f", null, [ExprType.FunctionOf(ExprType.String, ExprType.Int)], ExprType.Int));
        var body = "false";
        for (var i = 0; i < 24; i++)
        {
            body = $"f(x => {body})";
        }

        var result = Checker.Check(Spec.Parse(body), shape);
        Assert.False(result.Succeeded);
        Assert.Equal(ExprType.Error, result.Type);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(
            $"PM0215 checking took more than {Checker.WorkLimit} steps; it does too much work to finish",
            diagnostic.ToString());
    }
}
