using System.Text.RegularExpressions;
using Proofmark.Expressions;
using Proofmark.Generator.Tests.Binding;
using Proofmark.Scenarios;
using Xunit;

namespace Proofmark.Generator.Tests.Dogfood;

/// <summary>
/// Proofmark.Cel's claims about itself (Self/*.claims), each pure CEL, run three ways (Spec/Sweep/Dogfooding, L3): the
/// Evaluator, the C# the binder lowers the claim to (compiled and run as <see cref="Differential"/> runs it), and the
/// claim's cel-conformance twin, a case whose expression parses to the same tree. The hand-written value after the
/// arrow is what each way is held to, so two back ends sharing a front-end bug still disagree with it. A claim whose
/// value is altered (<see cref="ClaimMutation"/>) must no longer hold.
/// </summary>
public sealed partial class SelfClaims
{
    /// <summary>The Evaluator gives every claim's value, and gives something else for every altered one.</summary>
    [Fact]
    public void The_Evaluator_holds_every_self_claim_and_no_altered_one()
    {
        var verdicts = Verdicts();

        Assert.Equal(40, verdicts.Count);
        Assert.All(verdicts, v => Assert.True(v.Evaluator == Agrees, $"{v.Text}: the Evaluator {v.Evaluator}"));
        Assert.All(verdicts, v => Assert.True(v.Killed, $"{v.Text}: altered, it still holds"));
    }

    /// <summary>A self claim's three verdicts, whether its altered form failed, and why the binder did not lower it.</summary>
    internal sealed record Verdict(string Text, string Evaluator, string CSharp, string Twin, bool Killed, string? Failure);

    internal const string Agrees = "agrees";

    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Dogfood", "Self");

    /// <summary>Every line of every Self/*.claims file, read by ClaimParser, run three ways.</summary>
    internal static List<Verdict> Verdicts()
    {
        var claims = File.ReadAllLines(Path.Combine(Folder, "values.claims"))
            .Select((text, i) => (Text: text, Line: i + 1))
            .Where(static l => l.Text is not ("" or ['#', ..]))
            .Select(static l => (l.Text, Claim: Read(l.Text, l.Line)))
            .ToList();
        var operations = claims.Select(static c => c.Claim.When.Operation.Text).ToList();
        var failures = new string?[operations.Count];
        var lowered = operations.Select((o, i) => Differential.TryLower(o, out failures[i])).ToList();
        var csharp = Differential.Run(lowered);
        var twins = Twins();
        return
        [
            .. claims.Select((c, i) =>
            {
                var expected = ((ThenValue)c.Claim.Then.Single()).Text.Text;
                var want = Differential.Cel(expected);
                var evaluator = Differential.Cel(operations[i]);
                var mutated = ClaimMutation.Mutate(expected);
                return new Verdict(
                    c.Text,
                    evaluator == want ? Agrees : $"gave {evaluator}",
                    failures[i] is { } failure ? $"not lowered: {failure[..failure.IndexOf(' ', StringComparison.Ordinal)]}" : csharp[i] == want ? Agrees : csharp[i],
                    Twin(operations[i], want, twins),
                    mutated is not null && Differential.Cel(mutated) != evaluator,
                    failures[i]);
            }),
        ];
    }

    private static Claim Read(string text, int line)
    {
        var read = ClaimParser.ParseLine(text, new Position(line, 1));
        Assert.True(read.Diagnostics.Count == 0 && read.Line is Claim { When.Inputs.Count: 0 }, $"Self/values.claims:{line}: {string.Join("; ", read.Diagnostics)}");
        return (Claim)read.Line!;
    }

    /// <summary>
    /// The claim's twin in cel-conformance: <c>none</c>; <c>agrees</c> when its scalar value is the claim's; <c>value not
    /// compared</c> when its value is not a scalar (the conformance suite holds the Evaluator to it, which the claim agrees
    /// with); or what conformance gives instead.
    /// </summary>
    private static string Twin(string operation, string want, List<(Expr Tree, string? Value)> twins)
    {
        var tree = Parser.Parse(operation).Expression;
        var twin = twins.FirstOrDefault(t => t.Tree.Equals(tree));
        return twin.Tree is null ? "none"
            : twin.Value is null ? "value not compared"
            : twin.Value == want ? Agrees
            : $"conformance gives {twin.Value}";
    }

    /// <summary>Each vendored conformance case's tree, with its value written as the Evaluator writes it when it is a scalar.</summary>
    private static List<(Expr Tree, string? Value)> Twins()
    {
        var testdata = Path.Combine(OwnDocs.Root, "git-deps", "cel-conformance", "tests", "simple", "testdata");
        var twins = new List<(Expr, string?)>();
        foreach (var file in Directory.GetFiles(testdata, "*.textproto"))
        {
            foreach (Match test in Case().Matches(File.ReadAllText(file)))
            {
                var expr = test.Groups[1].Success ? test.Groups[1].Value : test.Groups[2].Value;
                if (Parser.Parse(Unescape(expr)).Expression is { } tree)
                {
                    twins.Add((tree, test.Groups[3].Success ? Scalar(test.Groups[3].Value, test.Groups[4].Value) : null));
                }
            }
        }

        return twins;
    }

    private static string Scalar(string kind, string value) => kind switch
    {
        "uint64_value" => $"{value}u",
        "string_value" => Differential.Cel($"\"{value}\""),
        "double_value" => Differential.Cel(value.Contains('.', StringComparison.Ordinal) ? value : $"{value}.0"),
        _ => value,
    };

    private static string Unescape(string text) => text.Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\'", "'", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);

    // A case's expression, in double or single quotes, and its value when it is a scalar: expr: "1 + 2" … value: { int64_value: 3 }.
    [GeneratedRegex("expr: (?:\"((?:[^\"\\\\]|\\\\.)*)\"|'((?:[^'\\\\]|\\\\.)*)')\\s*(?:(?:disable_check: true|check_only: true)\\s*)?(?:value: \\{ (int64_value|uint64_value|double_value|bool_value|string_value): \"?((?:[^\"\\\\}]|\\\\.)*?)\"? \\})?")]
    private static partial Regex Case();
}
