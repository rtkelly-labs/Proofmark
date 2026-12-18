using System.Reflection;
using System.Text.RegularExpressions;
using Proofmark.Expressions;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>
/// Every code slice 1 defines is listed once in docs/12-errors.md, every listed PM01–PM04 code is defined, every code
/// is pinned by a scenario in this suite's sources, no public entry point throws for any catalogue input, and each
/// row's Example gives exactly its Message: the catalogue is a spec that runs (Spec/Sweep/Dogfooding, L2).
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
        var documented = CodeRow().Matches(File.ReadAllText(Path.Combine(Root, "docs", "12-errors.md"))).Select(static m => m.Groups[1].Value).ToList();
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
        var examples = ExampleRow().Matches(File.ReadAllText(Path.Combine(Root, "docs", "12-errors.md"))).Select(static m => m.Groups[1].Value).ToList();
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

    /// <summary>
    /// Every PM01–PM04 row runs: its Example, read by the stage its code belongs to, gives <c>code message</c> exactly.
    /// An Example written in prose is built in code (<see cref="Built"/>); only <see cref="Exempt"/> rows, each with its
    /// reason, don't run, and run plus exempt is every row.
    /// </summary>
    [Fact]
    public void Every_core_row_s_example_gives_its_message()
    {
        var rows = Rows();
        Assert.Equal(Defined(), rows.Select(static r => r.Code).Order(StringComparer.Ordinal));
        var ran = rows.Where(static r => !Exempt.ContainsKey(r.Code)).ToList();
        Assert.Equal(rows.Count, ran.Count + Exempt.Count);
        Assert.All(ran, row => Assert.Equal($"{row.Code} {row.Message}", Diagnose(row.Code, row.Example)));
    }

    /// <summary>Rows whose Example can't run from the table, each with why and where it is pinned instead.</summary>
    private static readonly Dictionary<string, string> Exempt = new(StringComparer.Ordinal)
    {
        ["PM0311"] = "the message names its pattern as '…' and the limit is a second of wall clock; pinned with a 1 ms limit in ValueOperations.cs",
    };

    /// <summary>The PM01–PM04 rows of docs/12-errors.md: code, Example cell and Message, as written.</summary>
    internal static List<(string Code, string Example, string Message)> Rows() =>
    [
        .. CoreRow().Matches(File.ReadAllText(Path.Combine(Root, "docs", "12-errors.md")))
            .Select(static m => (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value)),
    ];

    /// <summary>
    /// What the row's Example gives, as <c>code message</c>: the first refusal of the parser (spec mode for PM04xx,
    /// unless the row says <c>in strict CEL</c>), then of the Checker (skipped when the row says <c>unchecked</c> or
    /// <c>unbound</c>), then the Evaluator's error.
    /// </summary>
    private static string Diagnose(string code, string example)
    {
        var (text, qualifier) = Built(example);
        if (text is null)
        {
            return Evaluation.Evaluator.Evaluate(Deep(), new Dictionary<string, Values.Value>()) is Values.ErrorValue built ? $"{built.Code} {built.Message}" : "no error";
        }

        var spec = code.StartsWith("PM04", StringComparison.Ordinal) && qualifier != "in strict CEL";
        var parsed = spec ? Spec.Parse(text) : Parser.Parse(text);
        if (!parsed.Succeeded)
        {
            return parsed.Diagnostics[0].ToString();
        }

        var bindings = new Dictionary<string, Values.Value>();
        if (qualifier == "over 1,001 items")
        {
            bindings["xs"] = Values.Value.List([.. Enumerable.Range(0, 1001).Select(static i => Values.Value.Of((long)i))]);
        }
        else if (qualifier is not ("unchecked" or "unbound"))
        {
            var checkedResult = Checker.Check(parsed, Shape.Empty);
            if (!checkedResult.Succeeded)
            {
                return checkedResult.Diagnostics[0].ToString();
            }
        }

        return Evaluation.Evaluator.Evaluate(parsed.Expression!, bindings) is Values.ErrorValue error ? $"{error.Code} {error.Message}" : "no error";
    }

    /// <summary>
    /// An Example cell as source text and its qualifier: <c>`1 + 'a'` unchecked</c> is the text and <c>unchecked</c>.
    /// A prose Example is built: 251 nested <c>(</c> as text; a tree built in code as <see langword="null"/>, for <see cref="Deep"/>.
    /// </summary>
    private static (string? Text, string Qualifier) Built(string example) => example switch
    {
        "251 nested `(`" => (new string('(', 251) + "1" + new string(')', 251), ""),
        "a tree built in code 251 levels deep" => (null, ""),
        _ => ExampleCell().Match(example) is { Success: true } cell
            ? (cell.Groups[1].Value, cell.Groups[2].Value)
            : throw new InvalidOperationException($"docs/12-errors.md: no way to run the Example '{example}'"),
    };

    /// <summary>A tree 251 levels deep, which the parser could never give.</summary>
    private static Expr Deep()
    {
        Expr deep = new ConstantExpr(Values.Value.Of(1L));
        for (var i = 0; i < SyntaxErrors.DepthLimit; i++)
        {
            deep = new CallExpr(null, Operators.Negate, [deep]);
        }

        return deep;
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

    [GeneratedRegex("^\\| (PM0[1-4]\\d\\d) \\| (.+?) \\| `(.*)` \\|$", RegexOptions.Multiline)]
    private static partial Regex CoreRow();

    [GeneratedRegex("^`([^`]+)`(?: (.+))?$")]
    private static partial Regex ExampleCell();
}
