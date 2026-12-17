using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Scenarios.Tests.Expressions;

/// <summary>
/// SpecParser, the spec surface's public front end: it reads what strict CEL reads to the same tree, and the spec forms
/// strict CEL refuses (named arguments, lambdas, zero-argument lambdas, a definition's lambda) as claims use them.
/// </summary>
public sealed class SpecSurface
{
    [Theory]
    [InlineData("NewPet(name: \"Rex\", age: 3)", "PM0409 named arguments aren't CEL; pass 'name' by position")]
    [InlineData("Some(2).Map(x => x + 1)", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    [InlineData("Defer(() => Ok)", "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)")]
    public void Reads_the_spec_forms_strict_cel_refuses(string text, string strict)
    {
        var spec = SpecParser.Parse(text);
        Assert.True(spec.Succeeded, string.Join("\n", spec.Diagnostics));
        Assert.Equal(text, spec.Expression!.ToString());
        Assert.Equal(strict, Parser.Parse(text).Diagnostics[0].ToString());
    }

    [Fact]
    public void Reads_a_lambda_as_a_definition_value_at_its_host_position()
    {
        var value = SpecParser.ParseDefinitionValue(new Source("x => x + 1", 4, 9));
        Assert.Equal("x => x + 1", Assert.IsType<LambdaExpr>(value.Expression).ToString());
        Assert.Equal(
            "PM0407 a lambda can only be an argument to a call or the value of a definition",
            SpecParser.Parse(new Source("x => x + 1", 4, 9)).Diagnostics[0].ToString());
        Assert.Equal((4, 9), (value.Source.Line, value.Source.Column));
    }

    [Theory]
    [InlineData("items.all(x, x > 0) && size(items) == 3")]
    [InlineData("{'a': [1, 2u, 3.0, b'x', null]}['a'][1]")]
    [InlineData("has(order.discount) ? order.total - order.discount : order.total")]
    public void Reads_strict_cel_to_the_same_tree(string text) => Assert.Equal(Parser.Parse(text).Expression, SpecParser.Parse(text).Expression);
}
