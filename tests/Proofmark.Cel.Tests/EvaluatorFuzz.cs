using CsCheck;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;
using Ops = Proofmark.Values.ValueOperations;

namespace Proofmark.Cel.Tests;

/// <summary>Fuzzing for the evaluator over code-built comprehensions, arbitrary conditions and shared value graphs.</summary>
public sealed class EvaluatorFuzz
{
    private static readonly Gen<Value> Conditions = Gen.OneOf<Value>(
        Gen.Bool.Select(Value.Of),
        Gen.Long.Select(Value.Of),
        Gen.Const<Value>(Value.Error("x", "y")),
        Gen.Const(Value.Null));

    [Fact]
    public void Code_built_comprehension_conditions_follow_the_same_rules_as_conditional()
        => Conditions.Sample(
            static condition =>
            {
                var loop = new ComprehensionExpr(
                    "x", new ListExpr([new ConstantExpr(Value.Of(0L))]), "@r", new ConstantExpr(Value.Of(0L)), new IdentifierExpr("p"),
                    new ConstantExpr(Value.Of(1L)), new IdentifierExpr("@r"), new CallExpr(null, "sum", []));
                var result = Evaluator.Evaluate(loop, new Dictionary<string, Value> { ["p"] = condition });
                var expected = condition switch
                {
                    BoolValue { Truth: true } => "1",
                    BoolValue => "0",
                    ErrorValue error => error.ToString(),
                    _ => "error(PM0305 sum() needs a bool condition, but got " + (condition is IntValue ? "an int" : "null") + ")",
                };
                Assert.Equal(expected, result.ToString());
            },
            iter: 200);

    [Fact]
    public void Shared_graph_comparisons_stay_fast_for_several_depths()
    {
        for (var depth = 0; depth < 24; depth++)
        {
            var shared = Value.List(Value.Of(0L));
            for (var i = 0; i < depth; i++)
            {
                shared = Value.List(shared, shared);
            }

            Assert.Equal("true", Ops.Equal(shared, shared).ToString());
            Assert.Equal("false", Ops.NotEqual(shared, shared).ToString());
        }
    }
}
