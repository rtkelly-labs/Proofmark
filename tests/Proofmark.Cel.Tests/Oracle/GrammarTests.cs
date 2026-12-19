using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests.Oracle;

public sealed class GrammarTests
{
    [Fact]
    public void Every_strict_transition_has_a_witness_that_round_trips()
    {
        var parser = new SlrParser();
        new Suites(parser, new CelOracle(new ProductionSyntax(), parser)).Witnesses();
    }

    [Fact]
    public void The_oracle_detects_wrong_operator_spans_and_refusals()
    {
        var production = new ProductionSyntax();
        var valid = production.Parse(new Source("x+y"), Mode.Strict);
        var call = Assert.IsType<CallExpr>(valid.Expression);
        var missingOperator = new CallExpr(null, call.Function, call.Arguments, call.Span);
        ISyntaxParser broken = new FixedSyntax(new(missingOperator, []));
        Assert.Throws<InvalidOperationException>(() => new CelOracle(production, broken).Check("x+y"));
        Assert.Throws<InvalidOperationException>(() => new CelOracle(broken, production).Check("x+y"));

        var error = production.Parse(new Source("("), Mode.Strict).Diagnostics.Single();
        foreach (var wrong in new[] { error with { Code = "PM0104" }, error with { Span = new(0, 1) } })
        {
            var altered = new FixedSyntax(new(null, [wrong]));
            Assert.Throws<InvalidOperationException>(() => new CelOracle(production, altered).Check("("));
        }
    }

    private sealed class FixedSyntax(ParseOutcome outcome) : ISyntaxParser
    {
        public ParseOutcome Parse(Source source, Mode mode) => outcome;
    }
}
