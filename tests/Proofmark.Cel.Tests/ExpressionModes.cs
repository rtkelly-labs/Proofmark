using CsCheck;
using Proofmark.Evaluation;
using Proofmark.Expressions;
using Proofmark.Values;
using Xunit;

namespace Proofmark.Cel.Tests;

/// <summary>Which front ends a case runs through; the other path is never run for it.</summary>
public enum Mode
{
    /// <summary>Strict CEL only: chiefly the spec forms it refuses, with exact text.</summary>
    StrictOnly,

    /// <summary>Pure CEL: strict CEL and the spec surface must read it to the same tree and give the same outcome.</summary>
    Shared,

    /// <summary>
    /// The .NET path only: the spec forms claims use, which the generator's Roslyn binder will bind to .NET symbols. Until
    /// it lands they run through the spec surface and the checker, with overloads standing in for the symbols.
    /// </summary>
    DotNetOnly,
}

/// <summary>
/// One mode-marked expression suite: each case says which paths it runs and what it gives on each. An outcome is the
/// first diagnostic when the text is refused; otherwise its type, and for a case that runs on the CEL evaluator its value:
/// <c>[2, 4, 6] : list(int)</c>. A definition case reads its text as a named definition's value, giving the printed tree.
/// </summary>
public sealed class ExpressionModes
{
    private const string NotCelLambda = "PM0410 lambdas aren't CEL; loop with a macro, as in xs.map(x, x + 1)";

    /// <summary>What the names mean, for every case: two values, and overloads standing in for .NET methods.</summary>
    private static readonly Shape Names = Shape.Empty
        .WithVariable("xs", ExprType.ListOf(ExprType.Int))
        .WithVariable("m", ExprType.MapOf(ExprType.String, ExprType.Int))
        .WithFunction(new FunctionOverload("NewPet", null, [ExprType.String, ExprType.Int], ExprType.String) { ParameterNames = ["name", "age"] })
        .WithFunction(new FunctionOverload("Map", null, [ExprType.ListOf(ExprType.ParameterOf("T")), ExprType.FunctionOf(ExprType.ParameterOf("U"), ExprType.ParameterOf("T"))], ExprType.ListOf(ExprType.ParameterOf("U"))))
        .WithFunction(new FunctionOverload("Later", null, [ExprType.FunctionOf(ExprType.ParameterOf("T"))], ExprType.ParameterOf("T")));

    /// <summary>Pieces of text where the two front ends could part: spec forms, and the punctuation around them.</summary>
    private static readonly Gen<string> Pieces = Gen.OneOf(
        new[] { "x", "1", "'a'", " ", "+", "(", ")", ",", ":", "=>", "()", "f(", "xs.all(", "a:", "x =>", "() =>", "[", "]", "{", "}", ".", "?", ".?", "[?", "&&", "=" }
            .Select(Gen.Const).ToArray());

    private static readonly Dictionary<string, Value> Values = new(StringComparer.Ordinal)
    {
        ["xs"] = Value.List(Value.Of(1L), Value.Of(2L), Value.Of(3L)),
        ["m"] = Value.Map([new(Value.Of("a"), Value.Of(1L))]),
    };

    public static TheoryData<Mode, string, bool, string> Cases => new()
    {
        // Strict CEL refuses each spec form, wherever it stands, and never reaches the spec path.
        { Mode.StrictOnly, "NewPet(name: \"Rex\", age: 3)", false, "PM0409 named arguments aren't CEL; pass 'name' by position" },
        { Mode.StrictOnly, "NewPet(\"Rex\", age: 3)", false, "PM0409 named arguments aren't CEL; pass 'age' by position" },
        { Mode.StrictOnly, "Later(() => 1)", false, NotCelLambda },
        { Mode.StrictOnly, "Map(xs, x => x + 1)", false, NotCelLambda },
        { Mode.StrictOnly, "x => x + 1", false, NotCelLambda },
        { Mode.StrictOnly, "(a, b) => a + b", false, NotCelLambda },
        { Mode.StrictOnly, "() => 1", false, NotCelLambda },

        // Pure CEL reads, checks and runs the same on both paths.
        { Mode.Shared, "1 + 2 * 3", false, "7 : int" },
        { Mode.Shared, "xs.map(x, x * 2)", false, "[2, 4, 6] : list(int)" },
        { Mode.Shared, "xs.filter(x, x > 1).size()", false, "2 : int" },
        { Mode.Shared, "xs.exists_one(x, x == 2)", false, "true : bool" },
        { Mode.Shared, "has(m.a) && m.a == 1", false, "true : bool" },
        { Mode.Shared, "m['a'] in [1, 2]", false, "true : bool" },
        { Mode.Shared, "'tea'.contains('e') ? 'yes' : 'no'", false, "\"yes\" : string" },
        { Mode.Shared, "[?m.?a, ?m[?'b']].map(x, x * 2)", false, "[2] : list(int)" },
        { Mode.Shared, "{?'a': m.?a.optMap(x, x + 1)}", false, "{\"a\": 2} : map(string, int)" },
        { Mode.Shared, "NewPet('Rex', 3)", false, "error(PM0313 there is no function 'NewPet') : string" },
        { Mode.Shared, "1 + 'a'", false, "PM0202 '+' can't add an int and a string; convert one with int() or string()" },
        { Mode.Shared, "(1 + 2", false, "PM0104 '(' at 1:1 is never closed; expected ')'" },
        { Mode.Shared, "a = 1", false, "PM0110 Proofmark has no assignment; did you mean '=='?" },
        { Mode.Shared, "xs.map(x, x * 2)", true, "xs.map(x, x * 2)" },

        // The spec surface's forms: named arguments, lambdas, zero-argument lambdas and definition lambdas.
        { Mode.DotNetOnly, "NewPet(name: \"Rex\", age: 3)", false, ": string" },
        { Mode.DotNetOnly, "NewPet(age: 3, name: \"Rex\")", false, ": string" },
        { Mode.DotNetOnly, "Map(xs, x => x + 1)", false, ": list(int)" },
        { Mode.DotNetOnly, "Map(xs, x => 'a')", false, ": list(string)" },
        { Mode.DotNetOnly, "Later(() => 'a')", false, ": string" },
        { Mode.DotNetOnly, "x => x + 1", true, "x => x + 1" },
        { Mode.DotNetOnly, "() => Ok", true, "() => Ok" },
        { Mode.DotNetOnly, "NewPet(age: \"Rex\", name: 3)", false, "PM0204 NewPet() can't take (age: a string, name: an int); it takes (name: a string, age: an int)" },
        { Mode.DotNetOnly, "1 + (x => x)", false, "PM0407 a lambda can only be an argument to a call or the value of a definition" },
        { Mode.DotNetOnly, "NewPet(name: 'Rex', 3)", false, "PM0403 a positional argument can't follow the named argument 'name'; name it too, or move it before 'name'" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Each_case_gives_its_outcome_on_every_path_it_runs(Mode mode, string text, bool definition, string outcome)
    {
        bool[] paths = mode switch
        {
            Mode.StrictOnly => [false],
            Mode.Shared => [false, true],
            _ => [true],
        };
        var trees = new List<Expr?>();
        foreach (var spec in paths)
        {
            var source = new Source(text);
            var parsed = spec ? (definition ? Spec.ParseDefinitionValue(source) : Spec.Parse(source)) : Parser.Parse(source);
            trees.Add(parsed.Expression);
            Assert.Equal(outcome, Outcome(parsed, definition, runs: mode != Mode.DotNetOnly));
        }

        _ = Assert.Single(trees.Distinct());
    }

    /// <summary>A definition value has no strict reading: strict CEL has no definitions, so it reads the text as an expression.</summary>
    [Fact]
    public void Strict_cel_has_no_definition_values()
        => Assert.Equal(NotCelLambda, Parser.Parse("x => x + 1").Diagnostics[0].ToString());

    /// <summary>The law behind Shared, over any text: what strict CEL reads, the spec surface reads the same; what it refuses for any fault but a spec form, the spec surface refuses the same.</summary>
    [Fact]
    public void The_spec_surface_is_a_superset_of_strict_cel()
    {
        Pieces.Array[1, 10].Select(string.Concat).Sample(
            static text =>
            {
                var strict = Parser.Parse(text);
                var spec = Spec.Parse(text);
                if (strict.Expression is { } tree)
                {
                    Assert.Equal(tree, spec.Expression);
                }
                else if (strict.Diagnostics[0].Code is not ("PM0409" or "PM0410"))
                {
                    Assert.Equal(strict.Diagnostics.Select(static d => d.ToString()), spec.Diagnostics.Select(static d => d.ToString()));
                }
            },
            iter: 5000);
    }

    private static string Outcome(ParseResult parsed, bool definition, bool runs)
    {
        if (parsed.Expression is not { } tree)
        {
            return parsed.Diagnostics[0].ToString();
        }

        if (definition)
        {
            return Printer.Print(tree);
        }

        var checkedResult = Checker.Check(parsed, Names);
        if (!checkedResult.Succeeded)
        {
            return checkedResult.Diagnostics[0].ToString();
        }

        return runs ? $"{Evaluator.Evaluate(tree, Values)} : {checkedResult.Type}" : $": {checkedResult.Type}";
    }
}
