using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests.Conformance;

/// <summary>
/// The vendored cel-conformance files (cel-expr/cel-conformance@52622f3; testdata/README.md lists the rest), run in
/// strict CEL through the parser, the checker and the evaluator; they are authoritative for strict mode. A case passes
/// when it gives its expected value (and its deduced type, when it names one), or an error where an error is expected,
/// and the spec surface reads its text to the same tree (Shared, in ExpressionModes' terms). Cases that don't hold yet
/// are listed in skips.txt with a reason; a skipped case must still fail, and every skip entry must match a case, so
/// the list shrinks rather than rots.
/// </summary>
public sealed class ConformanceSuite
{
    // A skip whose case holds on some hosts and not others, such as a time zone the host's database may lack: it may pass.
    private const string HostDependent = "depends on the host: ";

    private static readonly string Folder = Path.Combine(FindRoot(), "tests", "Proofmark.Cel.Tests", "Conformance");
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
        else if (!skip.Reason.StartsWith(HostDependent, StringComparison.Ordinal))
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
        var container = test.Text("container") ?? string.Empty;
        var typed = test.One<TextMessage>("typed_result");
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

            var result = Checker.Check(parsed, shape, container);
            if (!result.Succeeded)
            {
                return "check: " + result.Diagnostics[0];
            }

            // A typed result names the type the checker must deduce; a check-only case stops there.
            if (typed?.One<TextMessage>("deduced_type") is { } deduced)
            {
                var type = Proto.Type(deduced);
                if (type is null)
                {
                    return "expects a type outside the subset";
                }

                if (!type.Equals(result.Type))
                {
                    return $"expected the type {type}, got {result.Type}";
                }
            }

            if (test.One<string>("check_only") == "true")
            {
                return null;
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

        var actual = Evaluator.Evaluate(parsed.Expression!, bindings, Evaluator.DefaultStepLimit, container);
        if (test.Has("eval_error"))
        {
            return actual is not ErrorValue error ? $"expected an error, got {actual}"
                : Unsupported(error, test.One<TextMessage>("eval_error")!) ? $"expected a different error, got {error}"
                : null;
        }

        var expected = (test.One<TextMessage>("value") ?? typed?.One<TextMessage>("result")) is { } e ? Proto.Value(e) : Value.True;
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
        var cases = new Dictionary<string, TextMessage>(StringComparer.Ordinal);
        foreach (var path in Directory.GetFiles(Path.Combine(Folder, "testdata"), "*.textproto").Order(StringComparer.Ordinal))
        {
            var file = TextMessage.Parse(File.ReadAllText(path));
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
