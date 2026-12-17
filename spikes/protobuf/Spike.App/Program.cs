using System.Diagnostics;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Cel.Tests.Conformance;
using Proofmark.Values;
using Spike;

var mode = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT";
Console.WriteLine($"# Spike run ({mode}, {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription})");
Console.WriteLine();
Console.WriteLine("## Descriptor-driven probes");
var probes = Probes.Run();
foreach (var probe in probes)
{
    Console.WriteLine($"- [{(probe.Ok ? "ok" : "FAIL")}] {probe.Feature}: {probe.Detail}");
}

Console.WriteLine();
Console.WriteLine("## Conformance sample (proto3.textproto, wrappers.textproto)");
var directory = Path.Combine(AppContext.BaseDirectory, "testdata");
var cases = new[] { "proto3", "wrappers" }
    .SelectMany(file => TextMessage.Parse(File.ReadAllText(Path.Combine(directory, file + ".textproto")))
        .All<TextMessage>("section")
        .SelectMany(section => section.All<TextMessage>("test").Select(test => (Name: $"{file}/{section.Text("name")}/{test.Text("name")}", Test: test))))
    .ToList();

var verbatim = cases.Count(c => !Parser.Parse(c.Test.Text("expr")!).Succeeded && Parser.Parse(c.Test.Text("expr")!).Diagnostics[0].ToString().Contains("PM0113", StringComparison.Ordinal));
Console.WriteLine($"{cases.Count} cases; {verbatim} are refused verbatim by the parser with PM0113 (message construction).");
Console.WriteLine();

var verbose = args.Contains("--verbose");
foreach (var representation in new[] { Representation.AllFields, Representation.PresentOnly })
{
    var outcomes = cases.Select(c => (c.Name, Outcome: Run(c.Test, representation))).ToList();
    var passed = outcomes.Count(o => o.Outcome is null);
    Console.WriteLine($"### {representation}: {passed}/{cases.Count} pass");
    foreach (var group in outcomes.Where(o => o.Outcome is not null).GroupBy(o => Category(o.Outcome!)).OrderByDescending(g => g.Count()))
    {
        Console.WriteLine($"- {group.Count()} {group.Key} (e.g. {group.First().Name}: {group.First().Outcome})");
    }

    if (verbose)
    {
        foreach (var (name, outcome) in outcomes)
        {
            Console.WriteLine($"    {(outcome is null ? "pass" : "fail")} {name}{(outcome is null ? string.Empty : ": " + outcome)}");
        }
    }

    Console.WriteLine();
}

return probes.All(p => p.Ok) ? 0 : 1;

static string? Run(TextMessage test, Representation representation)
{
    var container = test.Text("container") ?? "cel.expr.conformance.proto3";
    var lowering = new Lowering(container, representation);
    string text;
    try
    {
        text = lowering.Lower(test.Text("expr")!);
    }
    catch (Exception e) when (e is InvalidOperationException or InvalidCastException or OverflowException or NotSupportedException or KeyNotFoundException)
    {
        // A conversion CEL refuses is the error the case expects; an unknown type is the spike's own gap.
        return test.Has("eval_error") && !e.Message.StartsWith("unknown message type", StringComparison.Ordinal) ? null : $"building a literal: {e.Message}";
    }

    if (test.All<TextMessage>("bindings").Any())
    {
        return "binds a message (object_value), which needs a text-format reader";
    }

    var parsed = Parser.Parse(text);
    if (!parsed.Succeeded)
    {
        return $"parse: {parsed.Diagnostics[0]}";
    }

    var actual = Evaluator.Evaluate(parsed.Expression!, lowering.Bindings, Evaluator.DefaultStepLimit, container);
    if (test.Has("eval_error"))
    {
        return actual is ErrorValue ? null : $"expected an error, got {actual}";
    }

    var typed = test.One<TextMessage>("typed_result");
    var expected = (test.One<TextMessage>("value") ?? typed?.One<TextMessage>("result")) is { } wanted ? Proto.Value(wanted) : Value.True;
    return expected is null ? "expects a message value (object_value), which needs a text-format reader"
        : actual.Equals(expected) ? null
        : $"expected {expected}, got {actual}";
}

static string Category(string outcome) => outcome switch
{
    _ when outcome.StartsWith("expects a message", StringComparison.Ordinal) => "expect a message as the result",
    _ when outcome.StartsWith("binds a message", StringComparison.Ordinal) => "bind a message",
    _ when outcome.StartsWith("building", StringComparison.Ordinal) => "fail while building a literal",
    _ when outcome.StartsWith("parse", StringComparison.Ordinal) => "fail to parse after lowering",
    _ when outcome.Contains("NestedEnum", StringComparison.Ordinal) || outcome.Contains("no variable", StringComparison.Ordinal) => "name an enum constant or type",
    _ when outcome.StartsWith("expected an error", StringComparison.Ordinal) => "expect an error and get a value",
    _ => "get a different value",
};
