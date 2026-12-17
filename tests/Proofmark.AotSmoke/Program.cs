using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Testing;
using Proofmark.Values;

// Exercises each AOT-safe entry point under NativeAOT: lex, parse (strict CEL and the spec surface), check, the composed
// rules, print, bounded evaluation, the value operations, and one rendered diagnostic. The exit code is the result; Console.WriteLine is a banned API.
var failures = new List<string>();

void Expect(bool holds, string what)
{
    if (!holds)
    {
        failures.Add(what);
    }
}

var shape = Shape.Empty.WithVariable("items", ExprType.ListOf(ExprType.Int));
var parsed = Parser.Parse("items.all(x, x > 0) && size(items) == 3 && 'tea'.contains('e')");
Expect(parsed.Succeeded, "parse");
Expect(Lexer.Tokenize(parsed.Source).Tokens.Count == 25, "tokens");
Expect(Checker.Check(parsed, shape).Type.Equals(ExprType.Bool), "check");
Expect(string.Equals(Parser.Parse(Printer.Print(parsed.Expression!)).Expression!.ToString(), parsed.Expression!.ToString(), StringComparison.Ordinal), "print");

var bindings = new Dictionary<string, Value>(StringComparer.Ordinal) { ["items"] = Value.List(Value.Of(1L), Value.Of(2L), Value.Of(3L)) };
Expect(Evaluator.Evaluate(parsed.Expression!, bindings).Equals(Value.True), "evaluate");
Expect(ValueOperations.Equal(Value.Of(1L), Value.Of(1.0)).Equals(Value.True), "heterogeneous equality");
Expect(ValueOperations.Add(Value.Of(long.MaxValue), Value.Of(1L)) is ErrorValue, "overflow is an error");
Expect(ValueOperations.Matches(Value.Of("tea"), Value.Of("^t.a$")).Equals(Value.True), "matches");
Expect(ValueOperations.Map(bindings["items"], static x => ValueOperations.Multiply(x, Value.Of(2L))).ToString() == "[2, 4, 6]", "map");

// Proofmark.Cel: strict CEL refuses the spec forms, the composed rules give CEL's types, and evaluation is bounded.
Expect(Parser.Parse("f(a: 1)").Diagnostics[0].ToString() == "PM0409 named arguments aren't CEL; pass 'a' by position", "strict named argument");
Expect(Parser.Parse("f(() => 1)").Diagnostics[0].Code == "PM0410", "strict lambda");
Expect(OperatorRules.Resolve(Operators.Add, null, [ExprType.Int, ExprType.Int])?.Equals(ExprType.Int) == true, "operator rules");
Expect(MacroRules.Item(ExprType.ListOf(ExprType.String))?.Equals(ExprType.String) == true && TypeRules.Literal(Value.True).Equals(ExprType.Bool), "type and macro rules");
Expect(
    Evaluator.Evaluate(Parser.Parse("items.all(x, items.all(y, true))").Expression!, bindings, 10) is ErrorValue { Code: "PM0318" },
    "step limit");
var contained = Parser.Parse("y == .y");
var names = Shape.Empty.WithVariable("y", ExprType.Int).WithVariable("com.y", ExprType.Int);
Expect(Checker.Check(contained, names, "com").Type.Equals(ExprType.Bool), "check in a container");
Expect(
    Evaluator.Evaluate(contained.Expression!, new Dictionary<string, Value>(StringComparer.Ordinal) { ["y"] = Value.Of(1L), ["com.y"] = Value.Of(2L) }, 100, "com").Equals(Value.False),
    "evaluate in a container");
Expect(Evaluator.Evaluate(Parser.Parse("dyn(1) == 1.0").Expression!, bindings).Equals(Value.True), "dyn");
Expect(Evaluator.Evaluate(Parser.Parse("type([1]) == list && type(int) == type").Expression!, bindings).Equals(Value.True), "type values");
Expect(Evaluator.Evaluate(Parser.Parse("{'content-type': 1}.`content-type`").Expression!, bindings).Equals(Value.Of(1L)), "backtick field");
Expect(Evaluator.Evaluate(Parser.Parse("{'a': 1}.transformMap(k, v, v + 1) == {'a': 2} && [5].exists(i, v, i == 0)").Expression!, bindings).Equals(Value.True), "two-variable macros");
Expect(Evaluator.Evaluate(Parser.Parse("timestamp('2009-02-13T23:31:30Z') + duration('1h') > timestamp(0) && timestamp(0).getHours('Asia/Kathmandu') == 5 && type(duration('1s')) == google.protobuf.Duration").Expression!, bindings).Equals(Value.True), "timestamps and durations");
var optionals = Parser.Parse("[?{'a': 1}.?a, ?optional.none()].map(x, x + 1)[?0].optMap(y, y * 2).orValue(0) == 4 && type(optional.none()) == optional_type");
Expect(Checker.Check(optionals, Shape.Empty).Type.Equals(ExprType.Bool), "check optionals");
Expect(Evaluator.Evaluate(optionals.Expression!, bindings).Equals(Value.True), "optionals");
Expect(
    ValueOperations.OrValue(ValueOperations.OptionalIndex(Value.OptionalOf(bindings["items"]), Value.Of(5L)), static () => Value.Of(0L)).Equals(Value.Of(0L))
        && TypeRules.OptionalField(ExprType.MapOf(ExprType.String, ExprType.Int))?.Equals(ExprType.OptionalOf(ExprType.Int)) == true,
    "optional value operations and type rules");

// Proofmark.Scenarios: the spec surface reads what strict CEL refuses.
Expect(Proofmark.Scenarios.SpecParser.Parse("Map(items, x => x + 1)").Expression is CallExpr { Arguments: [_, LambdaExpr] }, "spec lambda");
Expect(Proofmark.Scenarios.SpecParser.ParseDefinitionValue(new Source("() => 1")).Succeeded, "spec definition lambda");

var refused = Parser.Parse("1 +");
var rendered = refused.Diagnostics[0].Render();
Expect(rendered == "error PM0103 at 1:4\n1 +\n   ^ expected a value after '+', but the expression ended", "diagnostic");
Console.Out.WriteLine(rendered);

// Proofmark.Scenarios: a Gherkin text parses to its tree, and a bad one gives its exact error.
var good = Proofmark.Scenarios.Gherkin.GherkinParser.Parse("Feature: Pay\n  Scenario: ok\n    Given f(1) == 2\n");
Expect(good.Document.Feature?.Children.Count == 1, "gherkin");
var bad = Proofmark.Scenarios.Gherkin.GherkinParser.Parse("not gherkin");
Expect(
    bad.Diagnostics.Count == 1 && bad.Diagnostics[0].ToString() == "PM0610 'not gherkin' can't come here; expected the end of the " +
    "text, a '# language:' line, tags, 'Feature:', a comment or a blank line",
    "gherkin error");

// Proofmark.Scenarios: a claim line and its scenario give the same claim, and each prints in the other layout. The
// line is read in Unicode and the block in ASCII; both print in ASCII.
var line = Proofmark.Scenarios.ClaimParser.ParseLine("cart ── Place(cart) ──▶ Ok(1)    given f() == 1", new Position(1, 1));
Expect(line.Line is Proofmark.Scenarios.Claim { Then.Count: 1 } && line.Diagnostics.Count == 0, "claim line");
var block = Proofmark.Scenarios.ClaimParser.ParseBlock("(d = f() == 1)\ncart -- Place(cart) --> Ok(1)    given d", new Position(1, 1));
Expect(block.Claims.Count == 1 && block.Claims[0].Given[0] is Proofmark.Scenarios.GivenCondition { Name: "d" }, "claim block");
var printed = Proofmark.Scenarios.ClaimPrinter.TryPrintFeature("Pay", [(Proofmark.Scenarios.Claim)line.Line!], out var feature);
var scenarios = Proofmark.Scenarios.ScenarioParser.Parse(feature);
Expect(printed && scenarios.Claims.Count == 1 && scenarios.Claims[0].When.Operation.Text == "Place(cart)", "scenario");
Expect(
    Proofmark.Scenarios.ClaimPrinter.TryPrintLine(scenarios.Claims[0], out var back) &&
    back == "cart -- Place(cart) --> Ok(1)    given f() == 1",
    "layout conversion");

// Proofmark.Testing: a stand-in records a call, and a (f not called) note fails with its whole message.
var log = new CallLog();
_ = log.Record("f", [1, "a", new List<int> { 2, 3 }, (4, "b")]);
try
{
    Verdict.NotCalled(log, "f");
    failures.Add("not called: Verdict.NotCalled passed for a stand-in that was called");
}
catch (ClaimFailedException failure)
{
    Expect(failure.Message == "PM0502 f was called once, with (1, \"a\", [2, 3], (4, \"b\")); the claim says it was not called", "not called");
}

// Proofmark.Testing claims: a generated test's checks, the equality contract and CEL's functions. The calls here
// complete synchronously, so each task's outcome is read without awaiting.
Expect(ClaimCheck.Of(() => Task.FromResult(5L)).Gives("2, 3 ── Add() ──▶ 5", () => 5).IsCompletedSuccessfully, "gives");
var ran = new CallLog();
Expect(ClaimCheck.Runs("Ok(1) -- Switch(onOk) --> onOk(1) runs", ran, "onOk", [1], () => ran.Record("onOk", [1])).IsCompletedSuccessfully, "runs");
Expect(ClaimEquality.Equal(new List<int> { 1, 2 }, new List<long> { 1, 2 }) && ClaimEquality.Equal(Cel.Map(("a", 1)), new Dictionary<string, double> { ["a"] = 1.0 }), "claim equality");
ClaimProjections.Register<int[]>(items => items.ToList());
Expect(ClaimEquality.Equal(Enumerable.Repeat(1, 1).ToArray(), Enumerable.Repeat(1, 1).ToArray()), "claim projection");
Expect(Cel.Add(9223372036854775806L, 1L) == long.MaxValue && Cel.Divide(7UL, 2UL) == 3UL && Cel.Negate(1.5) == -1.5, "cel arithmetic");
Expect(Cel.Compare("Z", "a") < 0 && Cel.Concat("a", "b") == "ab" && Cel.Concat(Enumerable.Repeat(1, 1), Enumerable.Repeat(2, 1)).Count == 2, "cel order and concatenation");
Expect(Cel.Size("a😀") == 2 && Cel.In(2, new List<int> { 1, 2 }) && !Cel.And(() => throw new DivideByZeroException(), () => false), "cel functions");
try
{
    _ = ClaimCheck.GivesEqual("2, 3 ── Add() ──▶ 6", () => 5, () => 6.0);
    failures.Add("gives equal: ClaimCheck.GivesEqual passed for a claim that does not hold");
}
catch (ClaimFailedException failure)
{
    Expect(failure.Message == "PM0501 2, 3 ── Add() ──▶ 6 does not hold: it gave 5", "gives equal");
}

// Proofmark.Testing.Gherkin: a failed Given setup and a failed Then predicate throw their whole messages.
try
{
    Proofmark.Testing.Gherkin.ScenarioVerdict.SetupGave("createPet(NewPet(name: \"Rex\")) ──▶ Created", "Conflict");
}
catch (ClaimFailedException failure)
{
    Expect(failure.Message == "PM0701 setup failed: Given createPet(NewPet(name: \"Rex\")) ──▶ Created gave \"Conflict\"", "setup failed");
}

try
{
    Proofmark.Testing.Gherkin.ScenarioVerdict.DoesNotHold("response.total > 0", ("total", -5));
}
catch (ClaimFailedException failure)
{
    Expect(failure.Message == "PM0702 Then response.total > 0 does not hold: total is -5", "predicate failed");
}

// Proofmark.Testing.Fakes: a fake shaped as the generator writes one answers, fails an uncovered call, and checks
// not called.
if (Proofmark.AotSmoke.FakesSmoke.Run() is { } fakeFailure)
{
    failures.Add(fakeFailure);
}

// Proofmark.Hosting: a host reads a document through the catalogue, and locations map back to it.
if (HostingSmoke.Run() is { } hostingFailure)
{
    failures.Add(hostingFailure);
}

foreach (var failure in failures)
{
    Console.Error.WriteLine($"AOT smoke failed: {failure}");
}

return failures.Count == 0 ? 0 : 1;
