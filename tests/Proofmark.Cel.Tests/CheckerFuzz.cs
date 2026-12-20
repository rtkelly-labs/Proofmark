using CsCheck;
using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Fuzzing for the checker over generated overload shapes, speculative lambda trials and code-built trees.</summary>
public sealed class CheckerFuzz
{
    [Fact]
    public void Random_lambda_calls_in_overloaded_shapes_return_a_result()
        => Gen.Select(Gen.Int[0, 6], Gen.Bool).Sample(
            static (depth, hasStringVariable) =>
            {
                var body = "false";
                for (var i = 0; i < depth; i++)
                {
                    body = $"f(x => {body})";
                }

                var shape = Shape.Empty
                    .WithFunction(new FunctionOverload("f", null, [ExprType.FunctionOf(ExprType.Int, ExprType.Int)], ExprType.Int))
                    .WithFunction(new FunctionOverload("f", null, [ExprType.FunctionOf(ExprType.String, ExprType.Int)], ExprType.Int));
                if (hasStringVariable)
                {
                    shape = shape.WithVariable("s", ExprType.String);
                }

                var result = Checker.Check(Spec.Parse(body), shape);
                Assert.NotNull(result);
                Assert.All(result.Diagnostics, static d => Assert.NotEmpty(d.ToString()));
            },
            iter: 400);
}
