using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// Names as CEL resolves them in a container: most qualified first (<c>com.example.y</c>, <c>com.y</c>, <c>y</c>), a
/// leading <c>.</c> for the root only, the longest declared prefix of a dotted name, and macro variables shadowing all of it.
/// The checker and the evaluator resolve alike, so a checked and an unchecked run give the same value.
/// </summary>
public sealed class Containers
{
    private static readonly (string Name, ExprType Type, Value Value)[] Declared =
    [
        ("y", ExprType.String, Value.Of("y")),
        ("com.y", ExprType.String, Value.Of("com.y")),
        ("com.example.y", ExprType.String, Value.Of("com.example.y")),
        ("a.b", ExprType.MapOf(ExprType.String, ExprType.String), Value.Map([new(Value.Of("c"), Value.Of("a.b['c']"))])),
        ("a.b.c", ExprType.String, Value.Of("a.b.c")),
        ("m", ExprType.MapOf(ExprType.String, ExprType.Int), Value.Map([new(Value.Of("f"), Value.Of(1L))])),
    ];

    private static readonly Shape Names = Declared.Aggregate(Shape.Empty, static (shape, d) => shape.WithVariable(d.Name, d.Type));

    private static readonly Dictionary<string, Value> Bindings = Declared.ToDictionary(static d => d.Name, static d => d.Value, StringComparer.Ordinal);

    [Theory]
    [InlineData("y", "", "\"y\"")]
    [InlineData("y", "com", "\"com.y\"")]
    [InlineData("y", "com.example", "\"com.example.y\"")]
    [InlineData("y", "com.example.deep", "\"com.example.y\"")]
    [InlineData(".y", "com.example", "\"y\"")]
    [InlineData(".y", "", "\"y\"")]
    [InlineData("a.b.c", "", "\"a.b.c\"")]
    [InlineData(".a.b.c", "com", "\"a.b.c\"")]
    [InlineData("a.b['c']", "", "\"a.b['c']\"")]
    [InlineData("has(a.b.c)", "", "true")]
    [InlineData("m.f", "com", "1")]
    [InlineData("{'f': 2}.f", "com", "2")]
    [InlineData("['z'].exists(y, y == 'z')", "com.example", "true")]
    [InlineData("['z'].exists(y, .y == 'y')", "com.example", "true")]
    [InlineData("[{'c': 'z'}].exists(a, a.c == 'z')", "", "true")]
    [InlineData("[{'b': {'c': 'z'}}].exists(a, a.b.c == 'z')", "", "true")]
    [InlineData(".size('ab')", "com", "2")]
    public void Checked_and_unchecked_runs_resolve_the_same_name(string text, string container, string value)
    {
        var parsed = Parser.Parse(text);
        Assert.True(Checker.Check(parsed, Names, container).Succeeded, text);
        Assert.Equal(value, Evaluator.Evaluate(parsed.Expression!, Bindings, Evaluator.DefaultStepLimit, container).ToString());
    }

    [Theory]
    [InlineData(".y.z", "PM0206 '.z' needs a map, but got a string")]
    [InlineData("com.example.x", "PM0201 'com' isn't declared; the names are: a.b, a.b.c, com.example.y, com.y, m, y")]
    [InlineData(".x", "PM0201 '.x' isn't declared; the names are: a.b, a.b.c, com.example.y, com.y, m, y")]
    public void A_name_that_resolves_to_nothing_is_refused(string text, string message)
        => Assert.Equal(message, Checker.Check(Parser.Parse(text), Names, "com.example").Diagnostics.Single().ToString());

    [Theory]
    [InlineData("y", "error(PM0312 'y' has no value)")]
    [InlineData("a.b.c", "error(PM0312 'a' has no value)")]
    [InlineData(".y", "error(PM0312 '.y' has no value)")]
    public void Without_bindings_nothing_resolves(string text, string value)
        => Assert.Equal(value, Evaluator.Evaluate(Parser.Parse(text).Expression!, new Dictionary<string, Value>(StringComparer.Ordinal), Evaluator.DefaultStepLimit, "com").ToString());

    [Theory]
    [InlineData(".y")]
    [InlineData(".a.b.c")]
    [InlineData(".f(1)")]
    public void Leading_dot_names_are_cel_and_print_back(string text)
    {
        var strict = Parser.Parse(text).Expression!;
        Assert.Equal(strict, Spec.Parse(text).Expression);
        Assert.Equal(strict, Parser.Parse(Printer.Print(strict)).Expression);
    }

    [Fact]
    public void Without_a_container_the_old_overloads_resolve_dotted_names()
    {
        var parsed = Parser.Parse("a.b.c");
        Assert.Equal(ExprType.String, Checker.Check(parsed.Expression!, parsed.Source, Names).Type);
        Assert.Equal(Value.Of("a.b.c"), Evaluator.Evaluate(parsed.Expression!, Bindings));
    }

    [Fact]
    public void A_null_container_is_no_container()
    {
        var parsed = Parser.Parse("y");
        Assert.Equal(ExprType.String, Checker.Check(parsed, Names, null!).Type);
        Assert.Equal(Value.Of("y"), Evaluator.Evaluate(parsed.Expression!, Bindings, Evaluator.DefaultStepLimit, null!));
    }
}
