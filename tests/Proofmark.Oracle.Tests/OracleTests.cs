using CsCheck;
using Proofmark.Expressions;
using Xunit;
namespace Proofmark.Oracle.Tests;

internal sealed class FixedSyntax(ParseOutcome outcome) : ISyntaxParser
{
    public ParseOutcome Parse(Source source, Mode mode) => outcome;
}
public sealed class OracleTests
{
    [Fact]
    public void Options_and_corpus_agree_with_production_parsers()
        => Assert.True(Verification.Verify("examples"));
    [Fact]
    public void Every_strict_state_and_edge_has_a_witness_that_round_trips()
    {
        var machine = FarkleParser.Machine(Mode.Strict);
        Assert.False(machine.HasConflicts);
        var report = LrWitnesses.Walk(machine); var oracle = new CelOracle(new ProductionSyntax(), new FarkleParser());
        foreach (var word in report.Words)
        {
            var parsed = oracle.Check(word);
            Assert.True(parsed.Succeeded, word);
            var printed = Printer.Print(parsed.Expression!);
            var again = oracle.Check(printed);
            Assert.True(again.Succeeded && again.Expression!.Equals(parsed.Expression), word);
        }
        Assert.Equal(report.States, report.StatesWithWitness); Assert.Equal(report.Transitions, report.TransitionsCovered);
        Assert.NotEmpty(report.Words);
    }
    [Fact]
    public void Differential_negative_controls_and_depth_limits()
    {
        var production = new ProductionSyntax(); var valid = production.Parse(new Source("x+y"), Mode.Strict);
        var call = Assert.IsType<CallExpr>(valid.Expression);
        ISyntaxParser broken = new FixedSyntax(new(new CallExpr(null, call.Function, call.Arguments, call.Span), []));
        _ = Assert.Throws<InvalidOperationException>(() => new CelOracle(production, broken).Check("x+y"));
        _ = Assert.Throws<InvalidOperationException>(() => new CelOracle(broken, production).Check("x+y"));
        _ = Assert.Throws<InvalidOperationException>(() => new CelOracle(new FixedSyntax(valid), new FixedSyntax(new(null, []))).Check("x+y"));
        _ = Assert.Throws<InvalidOperationException>(() => new CelOracle(production, new FixedSyntax(production.Parse(new Source("x+y"), Mode.Strict))).Check("x + y"));
        _ = Assert.Throws<InvalidOperationException>(() => new CelOracle(production, new FixedSyntax(production.Parse(new Source("x-y"), Mode.Strict))).Check("x+y"));
        var error = production.Parse(new Source("("), Mode.Strict).Diagnostics.Single();
        foreach (var wrong in new[] { error with { Code = "PM0104" }, error with { Span = new Span(0, 1) } })
        {
            _ = Assert.Throws<InvalidOperationException>(() => new CelOracle(production, new FixedSyntax(new(null, [wrong]))).Check("("));
        }
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => production.Parse(new Source("1"), (Mode)99));
        _ = new Refused();
        _ = new Refused("message");
        _ = new Refused("message", new InvalidOperationException());
        var oracle = new CelOracle(production, new FarkleParser());
        foreach (var word in "as break const continue else for function if import let loop namespace package return var void while".Split(' '))
        {
            _ = oracle.Check(word);
            _ = oracle.Check(new Source(word + " => x"), Mode.Spec);
        }
        foreach (var depth in new[] { 249, 250 })
        {
            foreach (var text in new[]
            {
                new string('!', depth) + "x",
                new string('(', depth) + "x" + new string(')', depth),
                new string('[', depth) + "1" + new string(']', depth),
                string.Concat(Enumerable.Repeat("1+", depth)) + "1",
            })
            {
                _ = oracle.Check(text);
            }
            foreach (var suffix in new[] { ")", "]", "}", "?" })
            {
                _ = oracle.Check(new string('(', depth) + suffix);
            }
        }
    }
    [Fact]
    public void Framing_pools_slices_and_deep_stacks_grow_cleanly()
    {
        var production = new ProductionFraming();
        var upstream = new GherkinFraming();
        Assert.Empty(production.Parse("Feature: Empty\n").Slices);
        Assert.Empty(upstream.Parse("Feature: Empty\n").Slices);

        var many = "Feature: Many\n" + string.Concat(Enumerable.Range(0, 20).Select(static i => $"  Scenario: S{i}\n    Given f({i})\n"));
        var expected = production.Parse(many);
        var actual = upstream.Parse(many);
        Assert.True(expected.Succeeded && actual.Succeeded);
        Assert.Equal(expected.Slices, actual.Slices);
        Assert.True(expected.Slices.Length > 16);

        var oracle = new CelOracle(new ProductionSyntax(), new FarkleParser());
        var list = "[" + string.Join(", ", Enumerable.Repeat("1", 600)) + "]";
        Assert.True(oracle.Check(list).Succeeded);
        var ternary = string.Concat(Enumerable.Repeat("x ? y : ", 300)) + "z";
        Assert.False(new FarkleParser().Parse(new Source(ternary), Mode.Strict).Succeeded);
    }
    [Fact]
    [Trait("Category", "Deep")]
    public void Mutations_and_shrunk_fuzzing_agree()
    {
        var oracle = new CelOracle(new ProductionSyntax(), new FarkleParser());
        var report = LrWitnesses.Walk(FarkleParser.Machine(Mode.Strict));
        var mutations = ErrorWalker.Mutate(report.Words, 120, oracle.Check);
        Assert.True(mutations.Mutations > 1000 && mutations.Accepted > 0 && mutations.Rejected > 0);
        string[] pieces = ["x", "1", "1u", "1.5", "\"s\"", "b\"s\"", "true", "false", "null", "in", "+", "-", "*", "/", "%", "!",
            "==", "!=", "<", "<=", ">", ">=", "&&", "||", "?", ":", ".", ",", "(", ")", "[", "]", "{", "}", "=", "=>", "#", "`a-b`",
            "if", "for", "has", "map", "all", "exists", "exists_one", "existsOne", "filter", "transformList", "transformMap", "optMap",
            "optFlatMap", "9223372036854775808", "1e999", "\"\\q\"", "\"unclosed", "(x => x)", "f(", "::"];
        Gen.OneOf(pieces.Select(Gen.Const).ToArray()).Array[1, 12].Select(static parts => string.Join(" ", parts)).Sample(
            text =>
            {
                _ = oracle.Check(text);
                _ = oracle.Check(new Source(text), Mode.Spec);
                return true;
            },
            iter: 2000);
        Gen.String[Gen.Char["abcXYZ0129_+-*/%!=<>&|?:.,()[]{}'\"`\\ \n#@"], 0, 35].Sample(
            text =>
            {
                _ = oracle.Check(text);
                _ = oracle.Check(new Source(text), Mode.Spec);
                return true;
            },
            iter: 1000);
    }
}
