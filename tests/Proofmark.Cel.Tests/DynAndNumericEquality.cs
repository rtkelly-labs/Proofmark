using CsCheck;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// <c>dyn()</c> and numeric equality as CEL has them (cel-go and cel-java declare <c>_==_</c> as <c>(A, A) -&gt; bool</c>
/// and the cross-numeric orderings, such as <c>less_int64_double</c>, as standard). The checker refuses
/// <c>1 == 1.0</c> because the sides differ in type, and accepts <c>1 &lt; 1.0</c>; at run time numbers compare by value
/// across kinds, which <c>dyn()</c> reaches past the checker.
/// </summary>
public sealed class DynAndNumericEquality
{
    private static readonly IReadOnlyDictionary<string, Value> None = new Dictionary<string, Value>(StringComparer.Ordinal);

    [Theory]
    [InlineData("1 == 1.0", "PM0208 '==' compares an int with a double; write 1.0 == 1.0, or convert with double()")]
    [InlineData("1u != 1", "PM0208 '!=' compares a uint with an int; write 1 != 1, or convert with int()")]
    public void Equality_across_numeric_kinds_is_refused_when_checked(string text, string message)
        => Assert.Equal(message, Checker.Check(Parser.Parse(text), Shape.Empty).Diagnostics.Single().ToString());

    [Theory]
    [InlineData("1 == 1.0", "true")]
    [InlineData("1u != 1", "false")]
    [InlineData("dyn(1) == 1.0", "true")]
    [InlineData("dyn(2) == 1.0", "false")]
    [InlineData("1.0 == dyn(1u)", "true")]
    [InlineData("dyn(-0.0) == 0u", "true")]
    [InlineData("dyn(0.0 / 0.0) == 0", "false")]
    [InlineData("[1, 2] == dyn([1.0, 2u])", "true")]
    [InlineData("{1: 'a'} == dyn({1u: 'a'})", "true")]
    [InlineData("1 < 1.5", "true")]
    public void Numbers_compare_by_value_across_kinds_when_they_run(string text, string value)
        => Assert.Equal(value, Evaluator.Evaluate(Parser.Parse(text).Expression!, None).ToString());

    [Theory]
    [InlineData("dyn(1) == 1.0", "bool")]
    [InlineData("1 < 1.0", "bool")]
    [InlineData("dyn(1)", "dyn")]
    [InlineData("dyn([1, 2])", "dyn")]
    [InlineData("dyn(1) + 1", "int")]
    [InlineData("[dyn(1), 2u]", "list(dyn)")]
    [InlineData("{'a': dyn(1)}.a.b", "dyn")]
    public void Dyn_types_its_argument_as_any_value(string text, string type)
        => Assert.Equal(type, Checker.Check(Parser.Parse(text), Shape.Empty).Type.ToString());

    [Theory]
    [InlineData("dyn()", "PM0204 dyn() can't take nothing; it takes a value")]
    [InlineData("dyn(1, 2)", "PM0204 dyn() can't take (an int, an int); it takes a value")]
    [InlineData("1.dyn()", "PM0203 an int has no function 'dyn'")]
    public void Dyn_takes_exactly_one_value(string text, string message)
        => Assert.Equal(message, Checker.Check(Parser.Parse(text), Shape.Empty).Diagnostics.Single().ToString());

    [Fact]
    public void Dyn_gives_back_its_value_unchanged() => Gen.OneOf<Value>(
        Gen.Long.Select(Value.Of),
        Gen.ULong.Select(Value.Of),
        Gen.Double.Select(Value.Of),
        Gen.String.Select(Value.Of),
        Gen.Bool.Select(Value.Of)).Sample(value =>
    {
        var bindings = new Dictionary<string, Value>(StringComparer.Ordinal) { ["x"] = value };
        Assert.Equal(value, Evaluator.Evaluate(Parser.Parse("dyn(x)").Expression!, bindings));
        Assert.Equal(Evaluator.Evaluate(Parser.Parse("x == x").Expression!, bindings), Evaluator.Evaluate(Parser.Parse("dyn(x) == x").Expression!, bindings));
    });
}
