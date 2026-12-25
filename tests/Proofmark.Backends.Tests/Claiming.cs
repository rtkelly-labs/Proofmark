using Proofmark.Backends.Binding;
using Proofmark.Backends.Protocol;
using Proofmark.Backends.Running;
using Xunit;

namespace Proofmark.Backends.Tests;

/// <summary>
/// Claims against a real backend, beyond what the conformance kit asks of every language: each way a claim's parts meet
/// values CEL can't hold, and each refusal with its code.
/// </summary>
public sealed class Claiming(Claiming.Running running) : IClassFixture<Claiming.Running>
{
    /// <summary>One backend for the class: claims leave nothing behind.</summary>
    public sealed class Running : IDisposable
    {
        internal ClaimRunner Runner { get; } = new(static () => Kit.Start());

        public void Dispose() => Runner.Dispose();
    }

    [Theory]
    // An object is read by its fields, its members and its language's equality.
    [InlineData("Point", "1, 2 -- Point() --> Point(1, 2)")]
    [InlineData("Point", "1, 2 -- Point() --> {\"x\": 1, \"y\": 2}")]
    [InlineData("Point", "1, 2 -- Point() --> Point(_, 2)")]
    [InlineData("Point", "1, 2 -- Point().x --> 1")]
    [InlineData("Point.translate", "Point(1, 2) -- translate(1, 1).x --> 2")]
    [InlineData("Point.translate", "Point(1, 2) -- translate(1, 1).translate(1, 1) --> Point(3, 4)")]
    [InlineData("Lab.opaque", "-- opaque().size() --> 7")]
    // Lists and maps of objects keep them, and compare item by item.
    [InlineData("Lab.counters", "2 -- counters() --> [Counter(1), Counter(2)]")]
    [InlineData("Lab.counters", "2 -- counters() --> [Counter(1), _]")]
    [InlineData("Lab.counters", "2 -- counters()[1].increment() --> 3")]
    [InlineData("Lab.counters", "2 -- counters().size() --> 2")]
    [InlineData("Lab.counters", "2 -- size(counters()) --> 2")]
    [InlineData("Lab.shelf", "4 -- shelf() --> {\"first\": Counter(4)}")]
    [InlineData("Lab.shelf", "4 -- shelf() --> {\"first\": Counter(_)}")]
    [InlineData("Lab.shelf", "4 -- shelf().first.increment() --> 5")]
    // An outcome's operators work on values either side of the boundary.
    [InlineData("Kit.add", "2, 3 -- add() --> Kit.add(1, 1) + 3")]
    [InlineData("Kit.add", "2, 3 -- add() --> Kit.add(1, 1) == 2 ? 5 : 6")]
    [InlineData("Kit.add", "2, 3 -- add() --> Kit.add(1, 1) == 3 ? 6 : 5")]
    [InlineData("Kit.add", "2, 3 -- add() --> [Kit.add(2, 3), 6][0]")]
    [InlineData("Kit.add", "2, 3 -- add() --> [Point(5, 0), Point(6, 0)][0].x")]
    [InlineData("Kit.add", "2, 3 -- add() --> {\"a\": Kit.add(2, 3)}[\"a\"]")]
    [InlineData("Kit.echo", "true -- echo() --> Kit.add(1, 1) == 2 && Kit.add(1, 2) == 3")]
    [InlineData("Kit.echo", "false -- echo() --> Kit.add(1, 1) == 3 && Kit.divide(1, 0) == 3")]
    [InlineData("Kit.echo", "true -- echo() --> Kit.add(1, 1) == 2 || Kit.divide(1, 0) == 3")]
    [InlineData("Kit.echo", "true -- echo() --> Point(1, 2) != Point(2, 1)")]
    [InlineData("Kit.echo", "true -- echo() --> Kit.version.startsWith(\"1\")")]
    [InlineData("Kit.echo", "3 -- echo() --> size([Kit.add(1, 1), 2, 3])")]
    [InlineData("Kit.echo", "{\"a\": {\"b\": 1}} -- echo().a.b --> 1")]
    [InlineData("Kit.echo", "[3, 1] -- echo().filter(x, x > 2) --> [3]")]
    [InlineData("Kit.echo", "(least = 2)", "[3, 1] -- echo().filter(x, x > least).size() --> 1")]
    [InlineData("Lab.counters", "2 -- counters().map(c, c.count) --> [1, 2]")]
    [InlineData("Kit.echo", "[2, 3] -- echo() --> Lab.counters(2).map(c, c.count + 1)")]
    [InlineData("Lab.counters", "2 -- counters()[1].increment() == 3 --> true")]
    [InlineData("Lab.shelf", "4 -- shelf()[\"first\"].increment() --> 5")]
    [InlineData("Kit.echo", "7 -- echo() --> Lab.size(Lab.opaque())")]
    [InlineData("Kit.echo", "7 -- echo() --> Lab.opaque().size()")]
    // Definitions: values, functions, steps, and objects as they are now.
    [InlineData("Kit.add", "(two = 2)", "two, 3 -- add() --> two + 3")]
    [InlineData("Kit.add", "(two = Kit.add(1, 1))", "two, 3 -- add() --> 5")]
    [InlineData("Kit.add", "(add3 = add(_, 3))", "2 -- add3 --> 5")]
    [InlineData("Kit.apply", "(twice = x => x * 2)", "4 -- apply(twice) --> twice(4)")]
    [InlineData("Kit.apply", "(twice = x => x * 2)", "4 -- apply(twice) --> twice(4) runs")]
    [InlineData("Counter.increment", "(c = Counter(1))", "c -- increment() --> c.count")]
    [InlineData("Counter.increment", "(cs = Lab.counters(2))", "cs[1] -- increment() --> cs[1].count")]
    [InlineData("Counter.increment", "(cs = Lab.shelf(2))", "cs.first -- increment() --> cs.first.count")]
    // Functions: lambdas in scope of others, stand-ins and each default they give.
    [InlineData("Kit.apply", "3 -- apply(x => Kit.add(x, 1)) --> 4")]
    [InlineData("Kit.apply", "3 -- apply(x => Kit.apply(x, y => x + y)) --> 6")]
    [InlineData("Kit.apply", "3 -- apply(x => [x, x].size()) --> 2")]
    [InlineData("Kit.apply", "3 -- apply(f) --> 0")]
    [InlineData("Kit.apply", "3 -- apply(f) --> f(_) runs")]
    [InlineData("Lab.uint", "-- uint(f) --> 0u")]
    [InlineData("Lab.double", "-- double(f) --> 0.0")]
    [InlineData("Lab.bool", "-- bool(f) --> false")]
    [InlineData("Lab.string", "-- string(f) --> \"\"")]
    [InlineData("Lab.bytes", "-- bytes(f) --> b\"\"")]
    [InlineData("Lab.list", "-- list(f) --> []")]
    [InlineData("Lab.map", "-- map(f) --> {}")]
    [InlineData("Lab.point", "-- point(f) --> null")]
    [InlineData("Lab.maybe", "-- maybe(f) --> null")]
    [InlineData("Lab.pick", "true -- pick(then, other) --> then() runs    (other not called)")]
    [InlineData("Lab.pick", "false -- pick(then, other) --> null")]
    [InlineData("Lab.pick", "false -- pick(f, f) --> null")]
    [InlineData("Lab.catch", "-- catch(() => Kit.divide(1, 0)) --> \"Kit.DivideByZero\"")]
    // A lambda's parameter is any value the backend passes: an object, a map, or a function.
    [InlineData("Lab.call", "Point(1, 2) -- call(p => p.x) --> 1")]
    [InlineData("Lab.call", "Point(1, 2) -- call(p => p.translate(1, 1)) --> Point(2, 3)")]
    [InlineData("Lab.call", "Counter(1) -- call(c => [c.increment(), c.count]) --> [2, 2]")]
    [InlineData("Lab.call", "{\"a\": 1} -- call(m => m.a) --> 1")]
    [InlineData("Lab.call", "(one = x => 1)", "one -- call(g => g(5)) --> 1")]
    [InlineData("Lab.call", "2 -- call(n => [1, 2, 3].filter(x, x > n)) --> [3]")]
    [InlineData("Lab.call", "(sealed = Lab.opaque())", "sealed -- call(x => x) --> sealed")]
    // Overloads and conversions.
    [InlineData("Kit.scale", "2 -- scale() --> 4.0")]
    [InlineData("Kit.orElse", "null -- orElse(f) --> 0")]
    [InlineData("Kit.echo", "(echo = x => 9)", "3 -- Kit.echo() --> Kit.echo(3)")]
    [InlineData("Kit.echo", "version -- echo() --> \"1.0\"")]
    [InlineData("Kit.echo", "1 -- echo() --> [[1, 2].filter(x, x < 2)][0][0]")]
    [InlineData("Counter.doubled", "(c = Counter(2))", "-- c.doubled + 1 --> 5")]
    [InlineData("Lab.opaque", "-- opaque() --> Opaque(_)")]
    [InlineData("Kit.each", "[1, 2] -- each(visit) --> visit(2) runs")]
    [InlineData("Kit.describe(_)", "\"a\" -- describe() --> \"string\"")]
    [InlineData("Lab.either(int, _)", "1, 2 -- either() --> \"first\"")]
    [InlineData("Lab.either(_, int)", "1, 2 -- either() --> \"second\"")]
    [InlineData("Lab.either", "1, 2.5 -- either() --> \"first\"")]
    [InlineData("Lab.named", "5, key: 2 -- named() --> 3")]
    [InlineData("Lab.unsigned", "5 -- unsigned() --> 5u")]
    [InlineData("Lab.unsigned", "5u -- unsigned() --> 5u")]
    [InlineData("Lab.real", "5u -- real() --> 5.0")]
    [InlineData("Kit.add", "2u, 3 -- add() --> 5")]
    [InlineData("Lab.totals", "{\"a\": 1} -- totals() --> {\"a\": 1.0}")]
    [InlineData("Lab.any", "[1, \"a\"], {1: 2} -- any() --> 2")]
    [InlineData("Lab.later", "timestamp(\"2024-01-01T00:00:00Z\"), duration(\"1s\") -- later() --> timestamp(\"2024-01-01T00:00:00Z\")")]
    // Properties, constants, setups.
    [InlineData("Kit.version", "-- version --> \"1.0\"")]
    [InlineData("Kit.version", "-- Kit.version --> \"1.0\"")]
    [InlineData("Lab.none", "-- none() --> null")]
    [InlineData("Lab.none", "-- none() --> runs")]
    [InlineData("Counter.increment", "(c = Counter(1))", "c -- increment() --> 3    given c.increment() --> 2")]
    [InlineData("Lab.quiet", "-- quiet() --> throws Quiet")]
    [InlineData("Counter.doubled", "Counter(2) -- doubled --> 4")]
    [InlineData("Counter.doubled", "(c = Counter(2))", "-- c.doubled --> 4")]
    // An operation may be the block's own function, over the member or not.
    [InlineData("Kit.add", "(twice = x => add(x, x))", "3 -- twice --> 6")]
    [InlineData("Kit.add", "(twice = x => add(x, x))", "3 -- twice() --> 6")]
    [InlineData("Kit.add", "(twice = x => add(x, x))", "-- twice(3) --> twice(3)")]
    [InlineData("Kit.echo", "\"1.0\" -- echo() --> version")]
    [InlineData("Kit.echo", "b\"a\" -- echo() --> b\"a\"")]
    [InlineData("Lab.blob", "b\"a\" -- blob() --> b\"a\"")]
    [InlineData("Kit.echo", "{\"a\": Point(1, 2)} -- echo() --> {\"a\": Point(1, 2)}")]
    [InlineData("Kit.echo", "{\"a\": Point(1, 2)} -- echo().a.x --> 1")]
    [InlineData("Kit.echo", "3 -- echo() --> -Kit.echo(-3)")]
    [InlineData("Lab.boxed", "3 -- boxed() --> \"int\"")]
    [InlineData("Lab.boxed", "Point(1, 2) -- boxed() --> \"Point\"")]
    public void A_claim_holds(string header, params string[] lines)
    {
        var result = Assert.Single(Kit.Run(running.Runner, header, lines));

        Assert.True(result.Outcome == ClaimOutcome.Passed, $"{result.Code} {result.Message}");
        Assert.Equal((lines.Length + 1, 5, header, lines[^1]), (result.Line, result.Column, result.Member, result.Claim));
    }

    [Theory]
    [InlineData("PM0501", "it gave Point {\"x\": 1, \"y\": 2}", "Point", "1, 2 -- Point() --> Point(1, 3)")]
    [InlineData("PM0501", "it gave Point {\"x\": 1, \"y\": 2}", "Point", "1, 2 -- Point() --> Point(_, 3)")]
    [InlineData("PM0501", "it gave Point {", "Point", "1, 2 -- Point() --> Counter(_)")]
    [InlineData("PM0501", "it gave Point {", "Point", "1, 2 -- Point() --> Counter(1)")]
    [InlineData("PM0501", "it gave Point {", "Point", "1, 2 -- Point() --> 1")]
    [InlineData("PM0501", "it gave 5", "Kit.add", "2, 3 -- add() --> Point(1, 2)")]
    [InlineData("PM0501", "it gave 5", "Kit.add", "2, 3 -- add() --> Point(_, 2)")]
    [InlineData("PM0501", "it gave 5", "Kit.add", "2, 3 -- add() --> [_]")]
    [InlineData("PM0501", "it gave 5", "Kit.add", "2, 3 -- add() --> {\"a\": _}")]
    [InlineData("PM0501", "it gave [", "Lab.counters", "2 -- counters() --> [Counter(1)]")]
    [InlineData("PM0501", "it gave [", "Lab.counters", "2 -- counters() --> [_]")]
    [InlineData("PM0501", "it gave [", "Lab.counters", "2 -- counters() --> {\"a\": Counter(1)}")]
    [InlineData("PM0501", "it gave Opaque", "Lab.opaque", "-- opaque() --> Lab.opaque()")]
    [InlineData("PM0501", "it gave Opaque", "Lab.opaque", "-- opaque() --> Point(1, 2)")]
    [InlineData("PM0501", "it gave Opaque", "Lab.opaque", "-- opaque() --> 1")]
    [InlineData("PM0501", "it gave {", "Lab.shelf", "4 -- shelf() --> {\"first\": Counter(4), \"last\": Counter(4)}")]
    [InlineData("PM0501", "it gave {", "Lab.shelf", "4 -- shelf() --> {\"first\": _, \"last\": _}")]
    [InlineData("PM0501", "it gave {", "Lab.shelf", "4 -- shelf() --> {\"last\": Counter(4)}")]
    [InlineData("PM0501", "it gave {", "Lab.shelf", "4 -- shelf() --> {\"last\": _}")]
    [InlineData("PM0501", "it gave {", "Lab.shelf", "4 -- shelf() --> [Counter(4)]")]
    [InlineData("PM0501", "it threw Quiet", "Lab.quiet", "-- quiet() --> runs")]
    [InlineData("PM0501", "f was called once, with (3)", "Kit.apply", "3 -- apply(f) --> f(4) runs")]
    [InlineData("PM0501", "f was called once, with (3)", "Kit.apply", "3 -- apply(f) --> f() runs")]
    [InlineData("PM0501", "visit was not called", "Kit.each", "[] -- each(visit) --> visit(1) runs")]
    [InlineData("PM0501", "visit was called 4 times, with (1) and (2) and (3) first", "Kit.each", "[1, 2, 3, 4] -- each(visit) --> visit(5) runs")]
    [InlineData("PM0701", "setup failed: given Kit.add(1, 1) --> 3: it gave 2", "Kit.add", "2, 3 -- add() --> 5    given Kit.add(1, 1) --> 3")]
    [InlineData("PM0502", "f was called once, with (3); the claim says it was not called", "Kit.apply", "3 -- apply(f) --> 0    (f not called)")]
    [InlineData("PM0501", "(step is add(_, 1)) does not hold: it gave 3", "Kit.add", "(step = add(_, 1))", "2 -- step --> 4")]
    [InlineData("PM0501", "it threw nothing, and gave 5", "Kit.add", "2, 3 -- add() --> throws Quiet")]
    [InlineData("PM0501", "it threw Kit.DivideByZero", "Kit.divide", "1, 0 -- divide() --> throws Quiet")]
    [InlineData("PM0501", "visit was called twice, with (1) and (2)", "Kit.each", "[1, 2] -- each(visit) --> visit(3) runs")]
    [InlineData("PM0501", "it gave Point {", "Point", "1, 2 -- Point() --> Opaque(_)")]
    [InlineData("PM1002", "the backend stopped: it exited with code 0", "Kit.exit", "0 -- exit() --> runs")]
    public void A_claim_does_not_hold(string code, string message, string header, params string[] lines) => Stops(ClaimOutcome.Failed, code, message, header, lines);

    [Theory]
    [InlineData("PM0302", "divides by zero", "Kit.echo", "1 / 0 -- echo() --> 1")]
    [InlineData("PM0522", "with 2 '_'", "Kit.add", "(s = add(_, _))", "1 -- s --> 2")]
    [InlineData("PM0522", "its input from the claim", "Kit.add", "(s = add(1))", "-- s --> 2")]
    [InlineData("PM0522", "one input, at its '_'", "Kit.add", "(s = add(_, 1))", "1, 2 -- s --> 2")]
    [InlineData("PM0522", "matches any value only in an outcome", "Kit.add", "2, 3 -- add() --> _ + 1")]
    [InlineData("PM0522", "matches any value only in an outcome", "Kit.echo", "{\"a\": 1} -- echo() --> {_: 1}")]
    [InlineData("PM0525", "'a' is defined by itself", "Kit.echo", "(a = a)", "a -- echo() --> 1")]
    [InlineData("PM0525", "names no function the claim passes", "Kit.apply", "3 -- apply(x => x) --> nothing() runs")]
    [InlineData("PM0525", "'g' is passed to nothing", "Kit.apply", "3 -- apply(f) --> 0    (g not called)")]
    [InlineData("PM0525", "'y' is not defined; define it in the block, such as (y = 2)", "Kit.echo", "1 -- echo() --> y")]
    [InlineData("PM0525", "names no function the claim passes", "Kit.apply", "3 -- apply(f) --> Kit.f() runs")]
    [InlineData("PM0522", "says nothing about what the call gives", "Kit.add", "2, 3 -- add() --> _")]
    [InlineData("PM0525", "'f runs' names no function the claim passes", "Kit.apply", "3 -- apply(f) --> f runs")]
    [InlineData("PM1003", "a fault in it and not in the claim: the backend is broken", "Lab.hidden", "-- hidden() --> runs")]
    [InlineData("PM1004", "has no member 'other'; a claim here runs Kit.add", "Kit.add", "2, 3 -- other() --> 5")]
    [InlineData("PM1004", "has no member 'other'; a claim here runs Kit.add", "Kit.add", "2, 3 -- other --> 5")]
    [InlineData("PM1004", "Point has no member 'spin'", "Point", "1, 2 -- Point().spin() --> 1")]
    [InlineData("PM1004", "Point has no member 'z'", "Point", "1, 2 -- Point().z --> 1")]
    [InlineData("PM1004", "Opaque has no member 'z'", "Lab.opaque", "-- opaque().z --> 1")]
    [InlineData("PM1004", "5 has no member 'half'", "Kit.add", "2, 3 -- add().half() --> 1")]
    [InlineData("PM1004", "a pattern of no constructor the backend has with 3 parameters", "Point", "1, 2 -- Point() --> Point(1, 2, _)")]
    [InlineData("PM1004", "a pattern of no constructor the backend has with 1 parameters", "Point", "1, 2 -- Point() --> Nowhere(_)")]
    [InlineData("PM1005", "the input 'Kit.divide(1, 0)' has no value: it threw Kit.DivideByZero: divided by zero", "Kit.echo", "Kit.divide(1, 0) -- echo() --> 1")]
    [InlineData("PM1005", "the outcome 'Kit.divide(1, 0)' has no value", "Kit.echo", "1 -- echo() --> Kit.divide(1, 0)")]
    [InlineData("PM1005", "'a' is given twice", "Kit.add", "a: 2, a: 3 -- add() --> 5")]
    [InlineData("PM1005", "it takes 2, not 3", "Lab.named", "1, 2, key: 3 -- named() --> 5")]
    [InlineData("PM1005", "'key' is missing", "Lab.named", "1 -- named() --> 5")]
    [InlineData("PM1005", "'a' is int, not null", "Kit.add", "null, 1 -- add() --> 5")]
    [InlineData("PM1005", "'parts' is string, not 2", "Kit.join", "\"-\", \"a\", 2 -- join() --> \"\"")]
    [InlineData("PM1005", "'words' is list(string), not [1]", "Kit.tally", "[1] -- tally() --> {}")]
    [InlineData("PM1005", "'value' is map(string, double), not {1: 1.0}", "Lab.totals", "{1: 1.0} -- totals() --> {}")]
    [InlineData("PM1005", "'value' is map(string, double), not {\"a\": \"b\"}", "Lab.totals", "{\"a\": \"b\"} -- totals() --> {}")]
    [InlineData("PM1005", "no overload of Kit.add is one the header names; it has Kit.add(a: int, b: int) -> int", "Kit.add(string, _)", "2, 3 -- add() --> 5")]
    [InlineData("PM1005", "'(x, y) => x' takes 2, but it was called with 0", "Lab.pick", "false -- pick(f, (x, y) => x) --> 1")]
    [InlineData("PM1005", "'flag' is bool, not 1", "Lab.pick", "1 -- pick(f, f) --> 1")]
    [InlineData("PM1005", "'f' is function(int) -> int, not 1", "Kit.apply", "3 -- apply(1) --> 1")]
    [InlineData("PM1005", "'x' is int, not Opaque", "Kit.apply", "Lab.opaque() -- apply(f) --> 1")]
    [InlineData("PM1005", "'items' is list(int), not Opaque", "Kit.map", "Lab.opaque() -- map(f) --> 1")]
    [InlineData("PM1005", "'words' is list(string), not 1", "Kit.tally", "1 -- tally() --> {}")]
    [InlineData("PM1005", "'value' is map(string, double), not 1", "Lab.totals", "1 -- totals() --> {}")]
    [InlineData("PM1005", "'value' is uint, not -1", "Lab.unsigned", "-1 -- unsigned() --> 1u")]
    [InlineData("PM1005", "'a' is int, not 9223372036854775808", "Kit.add", "9223372036854775808u, 1 -- add() --> 1")]
    [InlineData("PM1005", "it has no parameter 'c'", "Kit.add", "2, c: 3 -- add() --> 5")]
    [InlineData("PM1005", "(true) does not fit Kit.describe(value: int) -> string or Kit.describe(value: string) -> string: 'value' is int, not true", "Kit.describe", "true -- describe() --> 1")]
    [InlineData("PM1005", "no overload of Kit.split is one the header names", "Kit.split(string)", "\"a\" -- split() --> 1")]
    [InlineData("PM1005", "Kit.join(separator: string, ...parts: string) -> string", "Kit.join", "1 -- join() --> 1")]
    [InlineData("PM1006", "(1, 2) fits more than one overload of Lab.either: Lab.either(a: int, b: double) -> string or Lab.either(a: double, b: int) -> string", "Lab.either", "1, 2 -- either() --> \"first\"")]
    [InlineData("PM1008", "names a member as only C# does", "Kit.operator +", "2, 3 -- add() --> 5")]
    [InlineData("PM1008", "names a member as only C# does", "Kit<int>.add", "2, 3 -- add() --> 5")]
    [InlineData("PM1008", "calls the Kit backend inside a macro", "Kit.echo", "[1].map(x, Kit.add(x, 1)) -- echo() --> [2]")]
    [InlineData("PM1004", "the claim never calls Kit.add", "Kit.add", "2 -- Kit.echo() --> 2")]
    [InlineData("PM1004", "the Kit backend has no member 'Kit.nothing'", "Kit.nothing", "2 -- nothing() --> 2")]
    [InlineData("PM1008", "which a backend can't build", "Kit.add", "2, 3 -- add() --> 5    given clock.now() == 1")]
    [InlineData("PM1009", "Opaque shows no fields, so CEL can't read it", "Lab.opaque", "-- size(Lab.opaque()) --> 7")]
    [InlineData("PM1004", "the claim never calls Kit.add", "Kit.add", "-- Point(1, 2).x --> 1")]
    [InlineData("PM1004", "has no member 'other'", "Kit.add", "-- other --> 5")]
    [InlineData("PM1004", "has no member 'two'", "Kit.add", "(two = 2)", "3 -- two() --> 5")]
    [InlineData("PM1005", "'this' is Counter, not 1", "Counter.increment", "1 -- increment() --> 5")]
    [InlineData("PM0303", "", "Kit.echo", "{\"a\": Point(1, 2)} -- echo().b --> 5")]
    [InlineData("PM0305", "", "Kit.echo", "1 -- echo() --> Kit.add(1, 1) && true")]
    [InlineData("PM1008", "calls no member of the Kit backend", "Kit.add", "-- size([1]) --> 1")]
    [InlineData("PM1004", "has no member '[1, 2]'", "Kit.add", "1 -- [1, 2] --> 1")]
    [InlineData("PM1004", "a pattern of no constructor", "Lab.opaque", "-- opaque() --> Lab.opaque().thing(_)")]
    [InlineData("PM1009", "a function is no CEL value", "Kit.echo", "1 -- echo() --> size(x => x)")]
    [InlineData("PM1009", "'Point(1, 2)' chooses with '?'", "Kit.echo", "1 -- echo() --> Point(1, 2) ? 1 : 2")]
    [InlineData("PM0305", "", "Kit.echo", "1 -- echo() --> Point(1, 2) && true")]
    [InlineData("PM1008", "names a member as only C# does", "M:Kit.add(System.Int32)", "2, 3 -- add() --> 5")]
    [InlineData("PM1008", "names a member as only C# does", "Kit add", "2, 3 -- add() --> 5")]
    [InlineData("PM1008", "calls no member of the Kit backend", "Kit.add", "-- [1, 2] --> 5")]
    [InlineData("PM1008", "has an optional part beside a value", "Kit.echo", "[?optional.of(Kit.version)] -- echo() --> 5")]
    [InlineData("PM1009", "chooses with '?', so it must be a bool", "Kit.echo", "Kit.add(1, 1) ? 1 : 2 -- echo() --> 5")]
    [InlineData("PM1009", "Opaque shows no fields, so CEL can't read it", "Lab.opaque", "-- opaque() --> Lab.opaque() + 1")]
    public void A_claim_is_refused(string code, string message, string header, params string[] lines) => Stops(ClaimOutcome.Refused, code, message, header, lines);

    [Fact]
    public void A_line_the_syntax_refuses_has_no_result_here()
    {
        var source = new ClaimsSource("kit.claims", [], [new ClaimsSourceBlock("Kit.add", [new ClaimsSourceLine(2, 5, "2, 3 -- add() --> 5", true), new ClaimsSourceLine(3, 5, "2, 2 -- add() --> 4", false)])]);

        var result = Assert.Single(running.Runner.Run(source, CancellationToken.None));

        Assert.Equal((3, ClaimOutcome.Passed), (result.Line, result.Outcome));
    }

    [Fact]
    public void Text_that_reads_as_no_expression_is_refused_and_never_run()
    {
        var result = Kit.Run(running.Runner, "Kit.add", "1 +, 2 -- add() --> 3")[0];

        Assert.Equal((ClaimOutcome.Refused, "PM1008"), (result.Outcome, result.Code));
    }

    [Fact]
    public void A_claim_that_reads_a_refused_definition_is_refused()
    {
        var source = new ClaimsSource("kit.claims", [], [new ClaimsSourceBlock("Kit.add", [new ClaimsSourceLine(2, 5, "(a = 1 +)", true), new ClaimsSourceLine(3, 5, "a, 2 -- add() --> 4", false)])]);

        var result = Assert.Single(running.Runner.Run(source, CancellationToken.None));

        Assert.Equal(("PM0525", "the definition of 'a' is refused, so the claim is not run; fix the definition"), (result.Code, result.Message));
    }

    [Fact]
    public void Claims_stop_when_they_are_cancelled() =>
        Assert.Throws<OperationCanceledException>(() => running.Runner.Run(Kit.Source("Kit.add", "2, 3 -- add() --> 5"), new CancellationToken(canceled: true)).ToList());

    [Fact]
    public void A_backend_that_can_t_start_is_tried_once()
    {
        var tried = 0;
        using var runner = new ClaimRunner(() =>
        {
            tried++;
            return new(new Script(static _ => []));
        });

        var results = Kit.Run(runner, "Kit.add", "2, 3 -- add() --> 5", "2, 2 -- add() --> 4");

        Assert.Equal((1, 2), (tried, results.Count(static result => result.Code == "PM1001")));
    }

    [Theory]
    [InlineData("Account", "Tour.Account")]
    [InlineData("slug", "Tour.slug")]
    [InlineData("other", null)]
    public void A_name_is_looked_for_in_each_thing_its_header_s_member_is_in(string name, string? found)
    {
        string[] has = ["Tour.Account.withdraw", "Tour.Account", "Tour.slug"];
        using var backend = new BackendConnection(new Script(line =>
            [has.Any(member => line.Contains($"\"{member}\"", StringComparison.Ordinal)) ? "\u001e{\"bound\":[{\"parameters\":[]}]}" : "\u001e{\"bound\":[]}"]));

        Assert.Equal(found, new MemberNames(backend, [], "Tour.Account.withdraw").Resolve(name)?.Name);
    }

    [Fact]
    public void The_runner_says_what_the_backend_has()
    {
        using var runner = new ClaimRunner(static () => new(new Script(static line => [
            line.Contains("hello", StringComparison.Ordinal) ? "\u001e{\"hello\":{\"protocol\":1,\"comments\":{\"files\":[\".x\"]}}}"
            : line.Contains("\"there\"", StringComparison.Ordinal) ? "\u001e{\"bound\":[{\"parameters\":[]}]}"
            : line.Contains("\"refused\"", StringComparison.Ordinal) ? "\u001e{\"refused\":\"it is generic\"}"
            : "\u001e{\"bound\":[]}"])));

        Assert.Equal([".x"], runner.Comments().Files);
        Assert.Equal((true, true, false), (runner.Has("there"), runner.Has("refused"), runner.Has("missing")));
    }

    [Fact]
    public void A_backend_that_goes_wrong_after_its_answer_is_let_go()
    {
        var scripts = new List<Script>();
        using var runner = new ClaimRunner(() =>
        {
            scripts.Add(new Script(static line => [
                line.Contains("hello", StringComparison.Ordinal) ? Script.Hello
                : line.Contains("\"bind\"", StringComparison.Ordinal) ? "\u001e{\"bound\":[{\"parameters\":[]}]}"
                : line.Contains("reset", StringComparison.Ordinal) ? "\u001e{}"
                : "\u001e{\"value\":null}"]));
            return new(scripts[^1]);
        });

        var results = Kit.Run(runner, "F", "-- F() --> null", "-- F() --> null");

        Assert.All(results, static result => Assert.Equal(ClaimOutcome.Passed, result.Outcome));
        Assert.Equal([true, true], scripts.Select(static script => script.Disposed));
    }

    private void Stops(ClaimOutcome outcome, string code, string message, string header, string[] lines)
    {
        var result = Kit.Run(running.Runner, header, lines)[^1];

        Assert.Equal((outcome, code), (result.Outcome, result.Code));
        Assert.Contains(message, result.Message, StringComparison.Ordinal);
    }
}
