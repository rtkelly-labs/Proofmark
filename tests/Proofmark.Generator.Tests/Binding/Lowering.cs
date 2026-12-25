using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Proofmark.Claims;
using Proofmark.Expressions;
using Proofmark.Generator.Binding;
using Proofmark.Generator.DocClaims;
using Xunit;

namespace Proofmark.Generator.Tests.Binding;

/// <summary>
/// How a claim's expressions become C#, one form at a time: the call (the documented member with the inputs in
/// parameter order, or a call on the first input), what it gives, and each name in the fixed order (lambda parameter,
/// definition, documented member, registered member, CEL function). Each row is a claim against one member of a small
/// library, and its C# (<c>call ──▶ expected</c>) or its failure (<c>PMxxxx @offset: message</c>), whole.
/// </summary>
public sealed class Lowering
{
    private const string Library = """
        [assembly: Proofmark.Testing.ProofmarkFunctions(typeof(Lib.Tags), typeof(Lib.Dup1), typeof(Lib.Dup2))]

        namespace Lib
        {
            public static class Calc
            {
                public static int Add(int a, int b) => a + b;

                public static int Twice(this int x) => x * 2;
            }

            public sealed class Box(int value)
            {
                public int Value => value;

                public Box Self => this;

                public int Plus(int n) => value + n;
            }

            public static class Tags
            {
                public static int One => 1;

                public static readonly int Three = 3;

                public static int Two() => 2;

                public static int Inc(int x) => x + 1;
            }

            public static class Dup1
            {
                public static int D(int x) => x;

                public static int V => 1;
            }

            public static class Dup2
            {
                public static int D(int x) => x;

                public static int V => 2;
            }
        }
        """;

    private static readonly Lazy<Compilation> Compiled = new(() => CSharpCompilation.Create(
        "Lib",
        [CSharpSyntaxTree.ParseText(Library, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
        [
            .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Where(static path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard.dll" or "mscorlib.dll"))
                .Select(static path => MetadataReference.CreateFromFile(path)),
            MetadataReference.CreateFromFile(typeof(Proofmark.Testing.ClaimCheck).Assembly.Location),
        ],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));

    private const string Add = "M:Lib.Calc.Add(System.Int32,System.Int32)";
    private const string Twice = "M:Lib.Calc.Twice(System.Int32)";
    private const string Plus = "M:Lib.Box.Plus(System.Int32)";
    private const string Value = "P:Lib.Box.Value";
    private const string New = "M:Lib.Box.#ctor(System.Int32)";

    [Theory]
    // The call: the documented static method takes the inputs, then its own arguments, in parameter order.
    [InlineData(Add, "1, 2 ── Add() ──▶ 3", "global::Lib.Calc.Add(1, 2) ──▶ 3")]
    [InlineData(Add, "[1], 2 ── Add() ──▶ 3", "global::Lib.Calc.Add(new[] { 1 }, 2) ──▶ 3")]
    [InlineData(Add, "1 ── Add(2) ──▶ 3", "global::Lib.Calc.Add(1, 2) ──▶ 3")]
    [InlineData(Add, "b: 2, a: 1 ── Add() ──▶ 3", "global::Lib.Calc.Add(1, 2) ──▶ 3")]
    [InlineData(Add, "1 ── Add(b: 2) ──▶ 3", "global::Lib.Calc.Add(1, 2) ──▶ 3")]
    [InlineData(Add, "b: 2 ── Add() ──▶ 3", "global::Lib.Calc.Add(b: 2) ──▶ 3")]
    [InlineData(Add, "1 ── Add(c: 2) ──▶ 3", "PM0520 @12: 'c' is not a parameter of Calc.Add(int, int)")]
    [InlineData(Add, "f(1), 2 ── Add() ──▶ 3", "PM0525 @0: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Add, "2, 3 ── Add() ──▶ \"a\" < f", "PM0525 @24: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Twice, "2 ── Twice() ──▶ 4", "global::Lib.Calc.Twice(2) ──▶ 4")]
    [InlineData(Add, "1 ── 2 + 3 ──▶ 5", "PM0522 @5: '2 + 3' after inputs is not a call; write the member the claim documents, such as Add(…)")]
    // An instance member: the first input is the receiver.
    [InlineData(Plus, "Box(1) ── Plus(2) ──▶ 3", "(new global::Lib.Box(1)).Plus(2) ──▶ 3")]
    [InlineData(Plus, "One ── Plus(2) ──▶ 3", "global::Lib.Tags.One.Plus(2) ──▶ 3")]
    [InlineData(Plus, "One, 2 ── Plus() ──▶ 3", "global::Lib.Tags.One.Plus(2) ──▶ 3")]
    [InlineData(Plus, "One ── Plus(n: 2) ──▶ 3", "global::Lib.Tags.One.Plus(n: 2) ──▶ 3")]
    [InlineData(Plus, "One ── Plus(n: f) ──▶ 3", "PM0525 @15: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Plus, "f ── Plus(2) ──▶ 3", "PM0525 @0: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Plus, "One ── Plus(f) ──▶ 3", "PM0525 @12: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Plus, "f ── Plus(g) ──▶ 3", "PM0525 @0: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Plus, "n: 1 ── Plus() ──▶ 3", "PM0522 @8: 'Plus' has only named inputs; give the value it is called on first")]
    [InlineData(Value, "One ── Value ──▶ 1", "global::Lib.Tags.One.Value ──▶ 1")]
    [InlineData(Value, "-1 ── Value ──▶ 1", "(-1).Value ──▶ 1")]
    // A constructor, and a call with no inputs.
    [InlineData(New, "── Box(1) ──▶ 1", "new global::Lib.Box(1) ──▶ 1")]
    [InlineData(New, "── Box(f) ──▶ 1", "PM0525 @7: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Add, "── Add(1, 2) ──▶ 3", "global::Lib.Calc.Add(1, 2) ──▶ 3")]
    [InlineData(Add, "── Add(1, f) ──▶ 3", "PM0525 @10: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    // Constants.
    [InlineData(Add, "1, 2 ── Add() ──▶ -3", "global::Lib.Calc.Add(1, 2) ──▶ (-3)")]
    [InlineData(Add, "1, 2 ── Add() ──▶ 3u", "global::Lib.Calc.Add(1, 2) ──▶ 3UL")]
    [InlineData(Add, "1, 2 ── Add() ──▶ [1.0, 1.5, -2.5, 1e300]", "global::Lib.Calc.Add(1, 2) ──▶ new[] { 1.0, 1.5, (-2.5), 1e300 }")]
    [InlineData(Add, "1, 2 ── Add() ──▶ [\"a\\n\", true, false, null, b\"ab\"]", "global::Lib.Calc.Add(1, 2) ──▶ new[] { \"a\\n\", true, false, null, new byte[] { 97, 98 } }")]
    // Operators keep CEL's meaning.
    [InlineData(Add, "1, 2 ── Add() ──▶ 1 + 2 * 3 - 4 / 2 % 3", "global::Lib.Calc.Add(1, 2) ──▶ 5")]
    [InlineData(Add, "1, 2 ── Add() ──▶ 9000000000 * 2 / 3 % 7000000000 - 1 + 2 * 3", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.Add(global::Proofmark.Testing.Cel.Subtract(global::Proofmark.Testing.Cel.Remainder(global::Proofmark.Testing.Cel.Divide(global::Proofmark.Testing.Cel.Multiply((9000000000L), (2L)), (3L)), (7000000000L)), (1L)), (6L))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ -(3 + 4)", "global::Lib.Calc.Add(1, 2) ──▶ (-7)")]
    [InlineData(Add, "1, 2 ── Add() ──▶ 2147483646 + 1", "global::Lib.Calc.Add(1, 2) ──▶ 2147483647")]
    [InlineData(Add, "1, 2 ── Add() ──▶ 2147483647 + 1", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.Add((2147483647L), (1L))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ 7 / 0", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.Divide((7L), (0L))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ 9223372036854775807 * 9223372036854775807", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.Multiply((9223372036854775807L), (9223372036854775807L))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ 9223372036854775807 + 1 - 1", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.Subtract(global::Proofmark.Testing.Cel.Add((9223372036854775807L), (1L)), (1L))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ size(\"ab\") + 3 * 4", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.Add(((long)global::Proofmark.Testing.Cel.Size(\"ab\")), (12L))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ 1 < 2 && 2 <= 3 || 3 > 4 && 4 >= 5", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.Or(() => global::Proofmark.Testing.Cel.And(() => (1 < 2), () => (2 <= 3)), () => global::Proofmark.Testing.Cel.And(() => (3 > 4), () => (4 >= 5)))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ !true == (1 != 2)", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.ClaimEquality.Equal((!true), (!global::Proofmark.Testing.ClaimEquality.Equal(1, 2)))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ 1 in [] ? [1, 2][0] : -One", "global::Lib.Calc.Add(1, 2) ──▶ (global::Proofmark.Testing.Cel.In(1, global::System.Array.Empty<object>()) ? (new[] { 1, 2 })[0] : (-global::Lib.Tags.One))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ {\"a\": 1}[\"a\"]", "global::Lib.Calc.Add(1, 2) ──▶ (global::Proofmark.Testing.Cel.Map((\"a\", 1)))[\"a\"]")]
    [InlineData(Add, "1, 2 ── Add() ──▶ size(\"ab\") + \"ab\".size() + size([])", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.Add(global::Proofmark.Testing.Cel.Add(((long)global::Proofmark.Testing.Cel.Size(\"ab\")), ((long)global::Proofmark.Testing.Cel.Size(\"ab\"))), ((long)global::Proofmark.Testing.Cel.Size(global::System.Array.Empty<object>())))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ \"ab\".contains(\"a\") && \"ab\".startsWith(\"a\") && \"ab\".endsWith(\"b\")", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.And(() => global::Proofmark.Testing.Cel.And(() => global::Proofmark.Testing.Cel.Contains(\"ab\", \"a\"), () => global::Proofmark.Testing.Cel.StartsWith(\"ab\", \"a\")), () => global::Proofmark.Testing.Cel.EndsWith(\"ab\", \"b\"))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ One.Self.Plus(2).ToString()", "global::Lib.Calc.Add(1, 2) ──▶ global::Lib.Tags.One.Self.Plus(2).ToString()")]
    [InlineData(Add, "1, 2 ── Add() ──▶ 1 + 1.5", "PM0202 @20: '+' can't add an int and a double; convert one with int() or double()")]
    [InlineData(Add, "1, 2 ── Add() ──▶ [\"a\"].map(x, x + 1)", "PM0202 @33: '+' can't add a string and an int; convert one with string() or int()")]
    [InlineData(Add, "1, 2 ── Add() ──▶ \"ab\".size() == 2", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.ClaimEquality.Equal(global::Proofmark.Testing.Cel.Size(\"ab\"), 2)")]
    [InlineData(Add, "1, 2 ── Add() ──▶ size(f)", "PM0525 @23: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Add, "2, 1 + 1u ── Add() ──▶ 3", "PM0202 @5: '+' can't add an int and a uint; convert one with int() or uint()")]
    [InlineData(Add, "1, 2 ── Add() ──▶ One - Three / Two() % Inc(1)", "global::Lib.Calc.Add(1, 2) ──▶ (global::Lib.Tags.One - ((global::Lib.Tags.Three / global::Lib.Tags.Two()) % global::Lib.Tags.Inc(1)))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ [][0] < 1 && [].exists(x, x > 0)", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.And(() => (([])[0] < 1), () => global::System.Linq.Enumerable.Any([], x => (x > 0)))")]
    [InlineData(Add, "1 + 1u, 2 ── Add() ──▶ 3", "PM0202 @2: '+' can't add an int and a uint; convert one with int() or uint()")]
    [InlineData(Add, "1, 2 ── Add() ──▶ (1 + 2).ToString()", "global::Lib.Calc.Add(1, 2) ──▶ (3).ToString()")]
    // Macros.
    [InlineData(Add, "1, 2 ── Add() ──▶ [1].all(x, x > 0) && [1].exists(x, x > 0) && [1].exists_one(x, x > 0)", "global::Lib.Calc.Add(1, 2) ──▶ global::Proofmark.Testing.Cel.And(() => global::Proofmark.Testing.Cel.And(() => global::System.Linq.Enumerable.All(new[] { 1 }, x => (x > 0)), () => global::System.Linq.Enumerable.Any(new[] { 1 }, x => (x > 0))), () => (global::System.Linq.Enumerable.Count(new[] { 1 }, x => (x > 0)) == 1))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ [[1].map(x, x + 1), [1].map(x, x > 0, x * 2), [1].filter(x, x > 0)]", "global::Lib.Calc.Add(1, 2) ──▶ new[] { global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Select(new[] { (1L) }, x => global::Proofmark.Testing.Cel.Add(x, (1L)))), global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Select(global::System.Linq.Enumerable.Where(new[] { (1L) }, x => (x > (0L))), x => global::Proofmark.Testing.Cel.Multiply(x, (2L)))), global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Where(new[] { (1L) }, x => (x > (0L)))) }")]
    [InlineData(Add, "1, 2 ── Add() ──▶ f.all(x, x > 0)", "PM0525 @18: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Add, "1, 2 ── Add() ──▶ [1].all(x, g > 0)", "PM0525 @29: 'g' is a stand-in, which is not run as a test yet; define it in the block, such as (g = x => x + 1)")]
    // Lambdas, their parameters, and keywords as names.
    [InlineData(Add, "1, 2 ── Add() ──▶ Inc((k, n) => k(n))", "global::Lib.Calc.Add(1, 2) ──▶ global::Lib.Tags.Inc((k, n) => k(n))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ Inc(class => class)", "global::Lib.Calc.Add(1, 2) ──▶ global::Lib.Tags.Inc(@class => @class)")]
    [InlineData(Add, "1, 2 ── Add() ──▶ Inc(class => class.Value)", "global::Lib.Calc.Add(1, 2) ──▶ global::Lib.Tags.Inc(@class => @class.Value)")]
    [InlineData(Add, "1, 2 ── Add() ──▶ Inc(_k => _k.Value)", "global::Lib.Calc.Add(1, 2) ──▶ global::Lib.Tags.Inc(_k => _k.Value)")]
    [InlineData(Add, "1, 2 ── Add() ──▶ Inc(k => k(f))", "PM0525 @29: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Add, "1, 2 ── Add() ──▶ Inc(k => f)", "PM0525 @27: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    // Registered members: a value, a call, an ambiguity.
    [InlineData(Add, "1, 2 ── Add() ──▶ One + Three + Two + Two() + Inc(1)", "global::Lib.Calc.Add(1, 2) ──▶ ((((global::Lib.Tags.One + global::Lib.Tags.Three) + global::Lib.Tags.Two()) + global::Lib.Tags.Two()) + global::Lib.Tags.Inc(1))")]
    [InlineData(Add, "1, 2 ── Add() ──▶ Inc(f)", "PM0525 @22: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Add, "1, 2 ── Add() ──▶ V", "PM0521 @18: 'V' is registered by Dup1 and Dup2; write Lib.Dup1.V or Lib.Dup2.V, or register only one of them")]
    [InlineData(Add, "1, 2 ── Add() ──▶ D(1)", "PM0521 @18: 'D' is registered by Dup1 and Dup2; write Lib.Dup1.D or Lib.Dup2.D, or register only one of them")]
    [InlineData(Add, "1, 2 ── Add() ──▶ Add(1, 2)", "global::Lib.Calc.Add(1, 2) ──▶ global::Lib.Calc.Add(1, 2)")]
    [InlineData(Plus, "f ── Plus(D(1)) ──▶ 3", "PM0525 @0: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)")]
    [InlineData(Value, "One ── Self ──▶ 1", "global::Lib.Tags.One.Self ──▶ 1")]
    [InlineData(Add, "1, 2 ── Add() ──▶ Sum", "PM0520 @18: 'Sum' is not a definition, a lambda parameter, Calc.Add(int, int) or a registered function; register the class that defines it with [assembly: ProofmarkFunctions(typeof(...))]")]
    // Forms not run as a test yet.
    [InlineData(Add, "1, 2 ── Add() ──▶ has(One.Self)", "PM0522 @18: has(One.Self) is not run as a test yet")]
    [InlineData(Add, "1, 2 ── Add() ──▶ {}", "PM0522 @18: an empty map {} has no type to write in C#; give it an entry")]
    public void A_claim_lowers_to_CSharp_or_fails_whole(string member, string claim, string expected) =>
        Assert.Equal(expected, Lowered(member, claim));

    [Theory]
    // Every failing operand stops the lowering at the first name that fails.
    [InlineData("-f")]
    [InlineData("!f")]
    [InlineData("f + 1")]
    [InlineData("f && true")]
    [InlineData("true || f")]
    [InlineData("1 + f")]
    [InlineData("f == 1")]
    [InlineData("f != 1")]
    [InlineData("f ? 1 : 2")]
    [InlineData("true ? f : 2")]
    [InlineData("true ? 1 : f")]
    [InlineData("f[0]")]
    [InlineData("[1][f]")]
    [InlineData("f.Value")]
    [InlineData("f.contains(\"a\")")]
    [InlineData("\"a\".contains(f)")]
    [InlineData("[f]")]
    [InlineData("{f: 1}")]
    [InlineData("{1: f}")]
    public void A_stand_in_anywhere_is_PM0525_at_it(string expression) =>
        Assert.Equal(
            $"PM0525 @{18 + expression.IndexOf('f', StringComparison.Ordinal)}: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)",
            Lowered(Add, $"1, 2 ── Add() ──▶ {expression}"));

    [Fact]
    public void A_definition_is_written_in_place_where_it_is_used() =>
        Assert.Equal(
            "global::Lib.Calc.Add(1, 2) ──▶ (3)",
            Lowered(Add, "(three = 1 + 2)\n1, 2 ── Add() ──▶ three"));

    [Fact]
    public void A_definition_that_fails_fails_where_it_is_used() =>
        Assert.Equal(
            "PM0525 @9: 'f' is a stand-in, which is not run as a test yet; define it in the block, such as (f = x => x + 1)",
            Lowered(Add, "(three = f)\n1, 2 ── Add() ──▶ three"));

    [Fact]
    public void A_definition_in_terms_of_itself_is_PM0522() =>
        Assert.Equal(
            "PM0522 @17: 'a' is defined in terms of itself",
            Lowered(Add, "(a = b + 1)\n(b = a + 1)\n1, 2 ── Add() ──▶ a"));

    [Fact]
    public void A_definition_called_as_a_function_is_PM0522() =>
        Assert.Equal(
            "PM0522 @37: 'inc' is a definition; call it as part of the member's call, such as Map(inc)",
            Lowered(Add, "(inc = x => x + 1)\n1, 2 ── Add() ──▶ inc(1)"));

    [Fact]
    public void Definitions_nested_past_32_deep_are_PM0522()
    {
        var chain = string.Join("\n", Enumerable.Range(1, 40).Select(static n => $"(d{n} = d{n - 1} + 1)")) + "\n(d0 = 0)";

        Assert.StartsWith(
            "PM0522 @",
            Lowered(Add, $"{chain}\n1, 2 ── Add() ──▶ d40"),
            StringComparison.Ordinal);
        Assert.EndsWith(": the claim nests definitions too deeply to write as C#", Lowered(Add, $"{chain}\n1, 2 ── Add() ──▶ d40"), StringComparison.Ordinal);
    }

    [Fact]
    public void Definitions_that_each_use_the_last_twice_stop_before_the_C_sharp_doubles_past_its_budget()
    {
        // Finding GEN-4: each use writes its definition in place, so (d1 = d0 + d0), (d2 = d1 + d1)… doubled the C# at
        // every level, and thirty lines of claim built gigabytes in the compiler.
        var chain = string.Join("\n", Enumerable.Range(1, 30).Select(static n => $"(d{n} = d{n - 1} + d{n - 1})")) + "\n(d0 = 1)";

        Assert.Equal(
            "PM0522 @212: 'd13' writes more than 65536 characters of C# where it is used; use each definition fewer times",
            Lowered(Add, $"{chain}\n1, 2 ── Add() ──▶ d30"));
    }

    /// <summary>The claim's last line lowered against <paramref name="member"/>, as the binder lowers it.</summary>
    private static string Lowered(string member, string block)
    {
        var compilation = Compiled.Value;
        var symbol = DocumentationCommentId.GetFirstSymbolForDeclarationId(member, compilation)!;
        var kind = member[0] == 'P' ? DocMemberKind.Property : symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } ? DocMemberKind.Constructor : DocMemberKind.Method;
        var target = DocTarget.Of(symbol, kind, kind == DocMemberKind.Constructor ? symbol.ContainingType.Name : symbol.Name);
        var parsed = ClaimParser.ParseBlock(block, new Position(1, 1), TestContext.Current.CancellationToken);
        Assert.True(parsed.Diagnostics.Count == 0, string.Join("\n", parsed.Diagnostics.Select(static d => d.Render())));
        var definitions = parsed.Lines.OfType<ClaimDefinition>().ToDictionary(static d => d.Name.Text, static d => d.Value, StringComparer.Ordinal);
        var claim = parsed.Claims[^1];
        var lowering = new ClaimLowering(ClaimScope.Of(compilation), target, definitions);
        var call = lowering.Call(claim.When.Inputs, claim.When.Operation);
        var expected = call is null ? null : lowering.Expected(claim.Then[0].Text);
        return lowering.Failure is { } failure ? $"{failure.Id} @{failure.Offset}: {failure.Message}" : $"{call} ──▶ {expected}";
    }
}
