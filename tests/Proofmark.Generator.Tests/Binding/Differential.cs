using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using CsCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Generator.Binding;
using Proofmark.Generator.DocClaims;
using Proofmark.Scenarios;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// The two back ends agree: an expression in the pure subset (literals, arithmetic, comparison, logic, strings, lists
/// and maps over int, double, bool and string) gives the same value through the Evaluator and through the C# the binder
/// lowers it to, compiled in a checked context and run. Values are compared as the Evaluator writes them, so
/// <c>[1, 2]</c> from an <c>int[]</c> matches <c>[1, 2]</c> from a list of int64. CEL runs a program as it is checked
/// first: an expression the Checker refuses (<c>1 + 1.5</c>) is an error, and the binder refuses it with the same PM02xx
/// before any C# is written. An error on one side must be an error on the other (an exception, or that refusal); C#
/// refusing to compile what CEL's rules accept is a difference, never an agreement. Which error is not compared.
/// <para>
/// The binder types the pure pieces with CEL's rules (<see cref="ClaimTypes"/>), so ints are 64-bit and checked,
/// division by zero is an error at run time, strings order ordinally and lists join, macro variables included.
/// </para>
/// </summary>
public sealed class Differential
{
    private static readonly Gen<string> Small = Gen.Int[-9, 9].Select(static n => n < 0 ? $"({n})" : n.ToString(CultureInfo.InvariantCulture));

    private static readonly Gen<string> Fraction = Gen.OneOf(Gen.Const("0.5"), Gen.Const("1.5"), Gen.Const("(-2.25)"), Gen.Const("0.0"), Gen.Const("3.0"));

    private static readonly Gen<string> Word = Gen.OneOf(Gen.Const("\"\""), Gen.Const("\"a\""), Gen.Const("\"sold out\""), Gen.Const("\"ab\""), Gen.Const("\"é😀\""));

    private static Gen<string> Int(int depth) => depth == 0
        ? Small
        : Gen.OneOf(
            Small,
            Gen.Select(Int(depth - 1), Gen.OneOf(Gen.Const("+"), Gen.Const("-"), Gen.Const("*")), Int(depth - 1)).Select(static (l, op, r) => $"({l} {op} {r})"),
            Gen.Select(Int(depth - 1), Gen.OneOf(Gen.Const("/"), Gen.Const("%")), Divisor(depth - 1)).Select(static (l, op, r) => $"({l} {op} {r})"),
            Int(depth - 1).Select(static e => $"(-{e})"),
            Str(depth - 1).Select(static s => $"size({s})"),
            IntList(depth - 1).Select(static l => $"size({l})"),
            Gen.Select(Bool(depth - 1), Int(depth - 1), Int(depth - 1)).Select(static (c, a, b) => $"({c} ? {a} : {b})"));

    /// <summary>
    /// A divisor C# cannot fold to a constant zero: a nonzero literal, or a size, which may be zero when it runs. C#
    /// refuses a constant zero divisor at compile time even in a branch that never runs, where CEL gives a value.
    /// </summary>
    private static Gen<string> Divisor(int depth) => Gen.OneOf(
        Gen.Int[1, 9].Select(static n => n.ToString(CultureInfo.InvariantCulture)),
        Gen.Int[-9, -1].Select(static n => $"({n})"),
        Str(Math.Max(depth, 0)).Select(static s => $"size({s})"));

    private static Gen<string> Double(int depth) => depth == 0
        ? Fraction
        : Gen.OneOf(
            Fraction,
            Gen.Select(Double(depth - 1), Gen.OneOf(Gen.Const("+"), Gen.Const("-"), Gen.Const("*"), Gen.Const("/")), Double(depth - 1)).Select(static (l, op, r) => $"({l} {op} {r})"),
            Gen.Select(Bool(depth - 1), Double(depth - 1), Double(depth - 1)).Select(static (c, a, b) => $"({c} ? {a} : {b})"));

    private static Gen<string> Str(int depth) => depth == 0
        ? Word
        : Gen.OneOf(
            Word,
            Gen.Select(Str(depth - 1), Str(depth - 1)).Select(static (l, r) => $"({l} + {r})"),
            Gen.Select(Bool(depth - 1), Str(depth - 1), Str(depth - 1)).Select(static (c, a, b) => $"({c} ? {a} : {b})"));

    private static Gen<string> IntList(int depth) => Int(depth).List[0, 3].Select(static items => $"[{string.Join(", ", items)}]");

    private static Gen<string> Bool(int depth) => depth == 0
        ? Gen.OneOf(Gen.Const("true"), Gen.Const("false"))
        : Gen.OneOf(
            Gen.Select(Int(depth - 1), Gen.OneOf(Gen.Const("<"), Gen.Const("<="), Gen.Const(">"), Gen.Const(">="), Gen.Const("=="), Gen.Const("!=")), Int(depth - 1)).Select(static (l, op, r) => $"({l} {op} {r})"),
            Gen.Select(Double(depth - 1), Gen.OneOf(Gen.Const("<"), Gen.Const(">="), Gen.Const("==")), Double(depth - 1)).Select(static (l, op, r) => $"({l} {op} {r})"),
            Gen.Select(Int(depth - 1), Double(depth - 1)).Select(static (l, r) => $"({l} == {r})"),
            Gen.Select(Str(depth - 1), Gen.OneOf(Gen.Const("=="), Gen.Const("!=")), Str(depth - 1)).Select(static (l, op, r) => $"({l} {op} {r})"),
            Gen.Select(Str(depth - 1), Gen.OneOf(Gen.Const("contains"), Gen.Const("startsWith"), Gen.Const("endsWith")), Str(depth - 1)).Select(static (s, f, t) => $"{s}.{f}({t})"),
            Gen.Select(Int(depth - 1), IntList(depth - 1)).Select(static (i, l) => $"({i} in {l})"),
            Gen.Select(IntList(depth - 1), IntList(depth - 1)).Select(static (l, r) => $"({l} == {r})"),
            Gen.Select(Bool(depth - 1), Gen.OneOf(Gen.Const("&&"), Gen.Const("||")), Bool(depth - 1)).Select(static (l, op, r) => $"({l} {op} {r})"),
            Bool(depth - 1).Select(static b => $"(!{b})"));

    private static Gen<string> Map(int depth) =>
        Gen.Select(Word, Int(depth), Int(depth)).Select(static (k, a, b) => $"{{{k}: {a}, \"z\": {b}}}");

    private static readonly Gen<string> Expression = Gen.OneOf(Int(3), Double(3), Str(2), Bool(3), IntList(2), Map(1));

    [Fact]
    public void The_Evaluator_and_the_generated_CSharp_agree_on_the_pure_subset() =>
        Expression.Array[150].Sample(Agree, iter: 10, threads: 1);

    [Theory]
    [InlineData("9223372036854775807 + 0")]
    [InlineData("1 / 0")]
    [InlineData("[1, 2] == [1, 2]")]
    [InlineData("{\"a\": 1}")]
    [InlineData("1 == 1.0")]
    [InlineData("0.0 / 0.0")]
    [InlineData("1 / size(\"\") == 1 && false")]
    [InlineData("1 / size(\"\") == 1 || true")]
    [InlineData("1 / size(\"\") == 1 && true")]
    [InlineData("\"a\" < \"b\"")]
    [InlineData("\"Z\" < \"a\"")]
    [InlineData("\"b\" >= \"ab\"")]
    [InlineData("\"a\" + \"b\"")]
    [InlineData("\"a\" + 1")]
    [InlineData("[1] + [2]")]
    [InlineData("[1] + [2, 3] == [1, 2, 3]")]
    [InlineData("2147483647 + 1")]
    [InlineData("9223372036854775807 + 1")]
    [InlineData("-9223372036854775807 - 1 - 1")]
    [InlineData("1 + 1.5")]
    [InlineData("1u + 1")]
    [InlineData("0u - 1u")]
    [InlineData("false ? 1 / 0 : 2")]
    [InlineData("true ? 2 : 1 / 0")]
    [InlineData("7 % 0")]
    [InlineData("-7 % 3")]
    [InlineData("-(-9223372036854775807 - 1)")]
    [InlineData("[\"a\"].exists(x, [\"b\"].exists(y, x < y))")]
    [InlineData("[[1]].map(x, x + x)")]
    [InlineData("[1, 2].map(x, x * 3000000000)")]
    [InlineData("1 && true")]
    [InlineData("!1")]
    [InlineData("1 ? 2 : 3")]
    [InlineData("true ? 1 : \"a\"")]
    [InlineData("[1].exists(x, 1)")]
    [InlineData("[1 + 1u].exists(x, true)")]
    [InlineData("[1].map(x, x, x)")]
    [InlineData("1u + 2u")]
    [InlineData("2u * 3u")]
    [InlineData("7u / 2u")]
    [InlineData("7u % 2u")]
    [InlineData("18446744073709551615u + 1u")]
    [InlineData("-(1.5 + 0.5)")]
    public void Edge_cases_agree(string expression) => Agree([expression]);

    /// <summary>Evaluates and runs each expression and fails with every one on which the two back ends differ.</summary>
    private static void Agree(string[] expressions)
    {
        var lowered = expressions.Select(Lower).ToList();
        var csharp = Run(lowered);
        var differences = new List<string>();
        for (var i = 0; i < expressions.Length; i++)
        {
            var cel = Cel(expressions[i]);
            if (cel != csharp[i])
            {
                differences.Add($"{expressions[i]}\n    CEL: {cel}\n    C#:  {csharp[i]}   ({lowered[i]})");
            }
        }

        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    /// <summary>
    /// The expression as CEL runs a program: checked first, so one the Checker refuses (<c>1 == 1.0</c>) is an error,
    /// then evaluated; written as the Evaluator writes values.
    /// </summary>
    internal static string Cel(string expression)
    {
        var parsed = Parser.Parse(expression);
        if (!Checker.Check(parsed, Shape.Empty).Succeeded)
        {
            return "error";
        }

        var evaluated = Evaluator.Evaluate(parsed.Expression!, new Dictionary<string, Value>());
        return evaluated is ErrorValue ? "error" : evaluated.ToString();
    }

    private static string Lower(string expression)
    {
        var csharp = TryLower(expression, out var failure);
        Assert.True(failure is null, $"{expression}: {failure}");
        return csharp;
    }

    /// <summary>
    /// The C# the binder lowers a strict CEL expression to, or <see cref="Refused"/> when CEL's rules refuse it; any other
    /// failure (a text that doesn't parse, a construct the lowering doesn't take) is <paramref name="failure"/>.
    /// </summary>
    internal static string TryLower(string expression, out string? failure)
    {
        var parsed = Parser.Parse(expression);
        if (parsed.Expression is null)
        {
            failure = string.Join("; ", parsed.Diagnostics);
            return Refused;
        }

        var scope = ClaimScope.Of(CSharpCompilation.Create("Empty"));
        var target = new DocTarget("Pure", "Echo", DocMemberKind.Method, IsStatic: true, IsExtension: false, [], "", "", "Pure.Echo()");
        var lowering = new ClaimLowering(scope, target, new Dictionary<string, ClaimText>());
        var csharp = lowering.Untyped(parsed.Expression, 0);
        failure = csharp is null && lowering.Failure?.Id.StartsWith("PM02", StringComparison.Ordinal) != true ? $"{lowering.Failure?.Id} {lowering.Failure?.Message}" : null;
        return csharp ?? Refused;
    }

    /// <summary>
    /// Compiles each lowered expression as a checked method returning object and runs it: each result written as the
    /// Evaluator writes values, or <c>error</c> when it threw or C# refused to compile it.
    /// </summary>
    internal static List<string> Run(List<string> lowered)
    {
        // A claim CEL's rules refuse never reaches C#: an error, as the Evaluator's is. C# refusing one CEL accepts is
        // a difference of its own, never an agreement.
        var results = lowered.Select(code => code == Refused ? "error" : CSharpRefused).ToList();
        var kept = Enumerable.Range(0, lowered.Count).Where(i => lowered[i] != Refused).ToList();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var source = new StringBuilder("public static class Pure\n{\n");
            foreach (var i in kept)
            {
                _ = source.Append(CultureInfo.InvariantCulture, $"    public static object E{i}() {{ checked {{ return {lowered[i]}; }} }}\n");
            }

            var compilation = CSharpCompilation.Create(
                "Pure",
                [CSharpSyntaxTree.ParseText(source.Append('}').ToString(), CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken)],
                References(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var refused = compilation.GetDiagnostics(TestContext.Current.CancellationToken)
                .Where(static d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => kept[d.Location.GetLineSpan().StartLinePosition.Line - 2])
                .ToHashSet();
            if (refused.Count > 0)
            {
                kept = [.. kept.Where(i => !refused.Contains(i))];
                continue;
            }

            using var image = new MemoryStream();
            Assert.True(compilation.Emit(image, cancellationToken: TestContext.Current.CancellationToken).Success);
            var context = new AssemblyLoadContext("differential", isCollectible: true);
            try
            {
                var pure = context.LoadFromStream(new MemoryStream(image.ToArray())).GetType("Pure")!;
                foreach (var i in kept)
                {
                    try
                    {
                        results[i] = Written(pure.GetMethod($"E{i}")!.Invoke(null, null));
                    }
                    catch (TargetInvocationException)
                    {
                        results[i] = "error";
                    }
                }
            }
            finally
            {
                context.Unload();
            }

            return results;
        }

        throw new InvalidOperationException("an expression C# refused was still in the second compilation");
    }

    /// <summary>What <see cref="Lower"/> gives for an expression CEL's rules refuse, with the Checker's PM02xx.</summary>
    internal const string Refused = "refused by CEL's rules";

    /// <summary>What <see cref="Run"/> gives for an expression C# refused to compile.</summary>
    internal const string CSharpRefused = "refused by C#";

    /// <summary>A C# result as the Evaluator writes the same value.</summary>
    private static string Written(object? result) => ToValue(result).ToString();

    private static Value ToValue(object? result) => result switch
    {
        int number => Value.Of(number),
        long number => Value.Of(number),
        ulong number => Value.Of(number),
        double number => Value.Of(number),
        bool truth => Value.Of(truth),
        string text => Value.Of(text),
        IDictionary map => Value.Map(map.Keys.Cast<object>().Select(key => new KeyValuePair<Value, Value>(ToValue(key), ToValue(map[key])))),
        IEnumerable items => Value.List(items.Cast<object?>().Select(ToValue)),
        _ => throw new InvalidOperationException($"no value for {result}"),
    };

    private static List<MetadataReference> References() =>
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(static path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard.dll" or "mscorlib.dll"))
            .Select(static path => MetadataReference.CreateFromFile(path)),
        MetadataReference.CreateFromFile(typeof(Proofmark.Testing.ClaimEquality).Assembly.Location),
    ];
}
