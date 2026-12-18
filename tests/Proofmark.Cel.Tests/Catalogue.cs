using System.Reflection;
using System.Text.RegularExpressions;
using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// Every code slice 1 defines is listed once in docs/errors.md, every listed PM01–PM04 code is defined, every code
/// is pinned by a scenario in this suite's sources, and no public entry point throws for any catalogue input.
/// </summary>
public sealed partial class Catalogue
{
    private static readonly string Root = FindRoot();
    private static readonly string[] Catalogues = ["Proofmark.Expressions.SyntaxErrors", "Proofmark.Expressions.TypeErrors", "Proofmark.Values.Errors"];

    /// <summary>The codes the core defines: the PMxxxx constants of its diagnostic and error catalogues.</summary>
    private static IReadOnlyList<string> Defined()
    {
        var core = typeof(Parser).Assembly;
        return [.. Catalogues
            .SelectMany(name => core.GetType(name, throwOnError: true)!.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(static f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(static f => (string)f.GetRawConstantValue()!)
            .Where(static c => CodePattern().IsMatch(c))
            .Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void Every_code_is_documented_once_and_every_documented_core_code_is_defined()
    {
        var documented = CodeRow().Matches(File.ReadAllText(Path.Combine(Root, "docs", "errors.md"))).Select(static m => m.Groups[1].Value).ToList();
        Assert.Equal(documented.Count, documented.Distinct(StringComparer.Ordinal).Count());
        var core = documented.Where(static c => CorePattern().IsMatch(c)).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(Defined(), core);
    }

    [Fact]
    public void Every_code_has_a_failure_scenario()
    {
        var scenarios = string.Concat(Directory.GetFiles(Path.Combine(Root, "tests", "Proofmark.Cel.Tests"), "*.cs").Where(static f => !f.EndsWith("Catalogue.cs", StringComparison.Ordinal)).Select(File.ReadAllText));
        Assert.All(Defined(), code => Assert.Contains(code, scenarios, StringComparison.Ordinal));
    }

    [Fact]
    public void No_public_entry_point_throws_for_any_catalogue_input()
    {
        var examples = ExampleRow().Matches(File.ReadAllText(Path.Combine(Root, "docs", "errors.md"))).Select(static m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(examples);
        foreach (var example in examples)
        {
            var source = new Source(example, 3, 5);
            _ = Lexer.Tokenize(source);
            var parsed = Parser.Parse(source);
            _ = Checker.Check(parsed, Shape.Empty);
            _ = parsed.Diagnostics.Select(static d => d.Render()).ToList();
            if (parsed.Expression is { } tree)
            {
                _ = Printer.Print(tree);
                _ = Evaluation.Evaluator.Evaluate(tree, new Dictionary<string, Values.Value>());
            }
        }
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

    [GeneratedRegex("^PM\\d{4}$")]
    private static partial Regex CodePattern();

    [GeneratedRegex("^PM0[1-4]\\d\\d$")]
    private static partial Regex CorePattern();

    [GeneratedRegex("^\\| (PM\\d{4}) \\|", RegexOptions.Multiline)]
    private static partial Regex CodeRow();

    [GeneratedRegex("^\\| PM0[1-4]\\d\\d \\| `([^`]+)`", RegexOptions.Multiline)]
    private static partial Regex ExampleRow();
}
