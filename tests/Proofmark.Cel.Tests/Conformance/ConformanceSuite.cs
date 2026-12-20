using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests.Conformance;

/// <summary>
/// The pinned cel-conformance subset (cel-expr/cel-conformance@52622f3, restored into git-deps/cel-conformance from
/// git-pins.json), run in strict CEL through the parser, the checker and the evaluator; it is authoritative for strict
/// mode. A case passes when it gives its expected value, or an error where an error is expected, and the spec surface
/// reads its text to the same tree (Shared, in ExpressionModes' terms). Cases outside Proofmark's subset are listed in
/// skips.txt with a reason; a skipped case must still fail, and every skip entry must match a case, so the list shrinks
/// rather than rots.
/// </summary>
public sealed class ConformanceSuite
{
    private static readonly string Root = FindRoot();
    private static readonly string Folder = Path.Combine(Root, "tests", "Proofmark.Cel.Tests", "Conformance");
    private static readonly string TestData = Path.Combine(Root, "git-deps", "cel-conformance", "tests", "simple", "testdata");
    private static readonly string[] SuiteFiles =
    [
        "basic.textproto",
        "comparisons.textproto",
        "conversions.textproto",
        "fields.textproto",
        "fp_math.textproto",
        "integer_math.textproto",
        "lists.textproto",
        "logic.textproto",
        "macros.textproto",
        "macros2.textproto",
        "parse.textproto",
        "plumbing.textproto",
        "string.textproto",
    ];
    private static readonly IReadOnlyDictionary<string, TextMessage> Cases = Load();
    private static readonly List<(string Key, string Reason)> Skips = File.ReadAllLines(Path.Combine(Folder, "skips.txt"))
        .Where(static l => l.Length > 0 && l[0] != '#')
        .Select(static l => (l.Split("  ", 2)[0].Trim(), l.Split("  ", 2)[1].Trim()))
        .ToList();

    public static TheoryData<string> Names() => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void Holds_unless_skipped_with_a_reason(string name)
    {
        var outcome = Run(Cases[name]);
        var skip = Skips.FirstOrDefault(s => name == s.Key || name.StartsWith(s.Key + "/", StringComparison.Ordinal));
        if (skip.Key is null)
        {
            Assert.True(outcome is null, $"{name}: {outcome}");
        }
        else
        {
            Assert.False(outcome is null, $"{name} now passes; remove '{skip.Key}' ({skip.Reason}) from skips.txt");
        }
    }

    [Fact]
    public void Every_skip_has_a_reason_and_matches_a_case()
    {
        Assert.All(Skips, s => Assert.False(string.IsNullOrWhiteSpace(s.Reason), s.Key));
        Assert.All(Skips, s => Assert.Contains(Cases.Keys, k => k == s.Key || k.StartsWith(s.Key + "/", StringComparison.Ordinal)));
        Assert.Equal(Skips.Count, Skips.Select(static s => s.Key).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>Why a case doesn't hold, or <c>null</c> when it does.</summary>
    private static string? Run(TextMessage test)
    {
        if (test.Text("container") is { Length: > 0 })
        {
            return "needs a container";
        }

        var parsed = Parser.Parse(test.Text("expr")!);
        if (!parsed.Succeeded)
        {
            return "parse: " + parsed.Diagnostics[0];
        }

        // Strict CEL is authoritative; the spec surface is a superset, so it must read every conformance text the same way.
        if (!parsed.Expression!.Equals(Spec.Parse(test.Text("expr")!).Expression))
        {
            return "the spec surface reads it differently";
        }

        if (test.One<string>("disable_check") != "true")
        {
            var shape = Shape.Empty;
            foreach (var declaration in test.All<TextMessage>("type_env"))
            {
                var ident = declaration.One<TextMessage>("ident");
                var type = ident?.One<TextMessage>("type") is { } t ? Proto.Type(t) : null;
                if (type is null)
                {
                    return "declares something other than a variable of a supported type";
                }

                shape = shape.WithVariable(declaration.Text("name")!, type);
            }

            var result = Checker.Check(parsed, shape);
            if (!result.Succeeded)
            {
                return "check: " + result.Diagnostics[0];
            }
        }

        var bindings = new Dictionary<string, Value>(StringComparer.Ordinal);
        foreach (var binding in test.All<TextMessage>("bindings"))
        {
            var value = binding.One<TextMessage>("value")?.One<TextMessage>("value") is { } v ? Proto.Value(v) : null;
            if (value is null)
            {
                return "binds a value outside the subset";
            }

            bindings[binding.Text("key")!] = value;
        }

        var actual = Evaluator.Evaluate(parsed.Expression!, bindings);
        if (test.Has("eval_error"))
        {
            return actual is not ErrorValue error ? $"expected an error, got {actual}"
                : Unsupported(error, test.One<TextMessage>("eval_error")!) ? $"expected a different error, got {error}"
                : null;
        }

        var expected = test.One<TextMessage>("value") is { } e ? Proto.Value(e) : Value.True;
        return expected is null ? "expects a value outside the subset"
            : actual.Equals(expected) ? null
            : $"expected {expected}, got {actual}";
    }

    /// <summary>
    /// Whether an error only says a name or function is missing when the case expected some other error, so the
    /// case would hold only because Proofmark lacks something.
    /// </summary>
    private static bool Unsupported(ErrorValue error, TextMessage expected)
    {
        var message = string.Join(" ", expected.All<TextMessage>("errors").Select(static e => e.Text("message")));
        return error.Code switch
        {
            "PM0312" => !message.Contains("undeclared reference", StringComparison.Ordinal) && !message.Contains("unknown variable", StringComparison.Ordinal),
            "PM0313" => !message.Contains("unbound function", StringComparison.Ordinal),
            _ => false,
        };
    }

    private static Dictionary<string, TextMessage> Load()
    {
        if (!Directory.Exists(TestData))
        {
            throw new DirectoryNotFoundException(
                $"Pinned cel-conformance fixtures not found at '{TestData}'. Run: dotnet run paket-files/build/github.com/rtkelly-labs/foundations/dotnet/scripts/git-restore.cs -- --manifest git-pins.json");
        }

        var cases = new Dictionary<string, TextMessage>(StringComparer.Ordinal);
        foreach (var name in SuiteFiles)
        {
            var file = TextMessage.Parse(File.ReadAllText(Path.Combine(TestData, name)));
            foreach (var section in file.All<TextMessage>("section"))
            {
                foreach (var test in section.All<TextMessage>("test"))
                {
                    cases[$"{file.Text("name")}/{section.Text("name")}/{test.Text("name")}"] = test;
                }
            }
        }

        return cases;
    }

    private static string FindRoot()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "global.json")))
        {
            directory = Path.GetDirectoryName(directory)!;
        }

        return directory;
    }
}
