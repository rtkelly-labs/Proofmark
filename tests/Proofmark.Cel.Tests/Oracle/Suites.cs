using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;

namespace Proofmark.Cel.Tests.Oracle;

internal sealed class Suites(SlrParser parser, CelOracle oracle)
{
    public void Witnesses()
    {
        var (grammar, table) = parser.Strict;
        var paths = new[] { grammar.WalkKPaths(2), grammar.WalkKPaths(3) };
        Require(table.Conflicts.Count == 0, "The strict grammar has SLR conflicts");
        Require(paths.All(p => p.CoveredProductions == grammar.Productions.Count), "Uncovered grammar production");
        var seeds = paths.SelectMany(p => p.Words.Select(x => x.Word));
        var walk = new LrWalker(grammar, table).Walk(seeds, oracle.Check);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"SLR: {grammar.Productions.Count} productions, {table.Conflicts.Count} conflicts, " +
            $"{walk.StatesWithWitness}/{walk.StatesTotal} states, {walk.TransitionsCoveredBySeeds} seed edges, " +
            $"{walk.TransitionsCovered}/{walk.TransitionsTotal} completed, {walk.WitnessWords} witnesses");
        Require(walk.Failures.Count == 0 && walk.StatesWithWitness == walk.StatesTotal &&
            walk.TransitionsCovered == walk.TransitionsTotal && walk.WitnessesRoundTrip == walk.WitnessWords,
            string.Join("\n", walk.Failures));
        foreach (var (text, code) in EdgeCorpus.Negative)
        {
            Require(oracle.Check(text).Diagnostics.Single().Code == code, text);
        }

        foreach (var input in EdgeCorpus.Valid)
        {
            Require(oracle.Check(new Source(input, 7, 11)).Succeeded, input);
        }

        foreach (var input in new[] { "f(x: 1)", "f(x => x)", "f(() => 42)", "f((x,y) => x + y)", "f(a: 1, 2)", "f(a: 1, a: 2)" })
        {
            oracle.Check(new Source(input), Mode.Spec);
            oracle.Check(new Source(input));
        }
        oracle.Check(new Source("x => x + 1"), Mode.Definition);
        oracle.Check(new Source("x => x + 1"), Mode.Spec);
    }

    public void Mutations()
    {
        // Freeze the mutation seeds independently of the extra rooted-call production.
        var original = CelGrammar.Build(rooted: false);
        var bases = original.WalkKPaths(2).Words.Concat(original.WalkKPaths(3).Words.Take(120)).ToList();
        var mutations = ErrorWalker.WalkOffPath(bases, 317, oracle.Check);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Mutations: {mutations.Parsed} accepted, {mutations.Rejected} rejected");
        Require(mutations.Parsed + mutations.Rejected == 121027, "One-token mutation inventory drift");
        var fuzz = ErrorWalker.Fuzz(20000, 5000, oracle.Check);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Fuzz: {fuzz.Parsed} accepted, {fuzz.Rejected} rejected");
        Require(fuzz.Parsed + fuzz.Rejected == 25000, "Fuzz inventory drift");
        var reach = ErrorWalker.Reachability(oracle);
        Require(reach.Count(r => r.StrictReachable) == 21 && reach.Count(r => r.SpecReachable) == 23, "Diagnostic inventory drift");
        foreach (int n in new[] { 249, 250 })
        {
            foreach (var text in new[] { new string('!', n) + "x", new string('(', n) + "x" + new string(')', n),
                new string('[', n) + "1" + new string(']', n), string.Concat(Enumerable.Repeat("1+", n)) + "1" })
            {
                Require(oracle.Check(new Source(text)).Succeeded == (n == 249), "Depth boundary");
            }
        }
    }

    public void Typed()
    {
        var shapes = Shapes.Build(11);
        var random = new SampleSequence(4242);
        int errors = 0;
        for (int i = 0; i < 1200; i++)
        {
            var shape = shapes[i % shapes.Count];
            var target = i % 3 == 0 ? ExprType.Bool : Shapes.TargetPool[random.Next(Shapes.TargetPool.Length)];
            var generated = new TypedGenerator(shape.Shape, shape.Functions, 1000 + i).Gen(target, 2 + i % 4);
            var text = Printer.Print(generated);
            var outcome = oracle.Check(text);
            Require(outcome.Succeeded, $"Typed parse seed={1000 + i} {text}");
            var parse = new ParseResult(new Source(text), outcome.Expression, []);
            var check = Checker.Check(parse, shape.Shape);
            Require(check.Succeeded && target.Equals(check.Type) &&
                parse.Expression!.Equals(oracle.Check(Printer.Print(parse.Expression)).Expression), $"seed={1000 + i} {target} {text}");
            if (Evaluator.Evaluate(parse.Expression!, shape.Bindings) is ErrorValue)
            {
                errors++;
            }
        }
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Typed: 1200 exact types, {errors} runtime errors.");
    }

    private static void Require(bool ok, string failure)
    {
        if (!ok)
        {
            throw new InvalidOperationException(failure);
        }
    }
}
