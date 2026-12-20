using CsCheck;
using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Fuzzing for the parser and its front ends: arbitrary text must never make strict, spec or definition parsing throw.</summary>
public sealed class ParserFuzz
{
    private static readonly Gen<string> Texts = Gen.Char.Array[0, 80].Select(static chars => new string(chars));

    [Fact]
    public void Arbitrary_text_never_throws_on_strict_spec_check_or_definition_paths()
        => Texts.Sample(
            static text =>
            {
                var source = new Source(text);
                foreach (var parsed in new[] { Parser.Parse(text), Spec.Parse(text), Spec.ParseDefinitionValue(source) })
                {
                    Assert.All(parsed.Diagnostics, static d => Assert.NotEmpty(d.Render()));
                    if (parsed.Expression is { } expression)
                    {
                        Assert.NotNull(expression.ToString());
                    }
                }

                _ = Checker.Check(Parser.Parse(text), Shape.Empty);
                _ = Checker.Check(Spec.Parse(text), Shape.Empty);
            },
            iter: 2000);
}
