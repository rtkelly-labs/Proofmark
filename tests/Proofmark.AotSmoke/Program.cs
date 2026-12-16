using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;

// Exercises each AOT-safe entry point under NativeAOT: lex, parse, check, print, the value operations, and one
// rendered diagnostic. The exit code is the result; Console.WriteLine is a banned API.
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

var refused = Parser.Parse("1 +");
var rendered = refused.Diagnostics[0].Render();
Expect(rendered == "error PM0103 at 1:4\n1 +\n   ^ expected a value after '+', but the expression ended", "diagnostic");
Console.Out.WriteLine(rendered);

foreach (var failure in failures)
{
    Console.Error.WriteLine($"AOT smoke failed: {failure}");
}

return failures.Count == 0 ? 0 : 1;
