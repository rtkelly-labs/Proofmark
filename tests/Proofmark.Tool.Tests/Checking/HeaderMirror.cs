using System.Reflection;
using CsCheck;
using Proofmark.Tool.Claims;
using Xunit;

namespace Proofmark.Tool.Tests.Checking;

/// <summary>
/// The tool reads a name header as the generator does: its mirror of the generator's <c>ClaimsHeader</c> gives the same
/// answer for every header the engine's suites and realpackages write, and for every way to write one wrong. When the
/// parser moves to Proofmark.Claims the tool calls it, and this cross-check and the mirror go.
/// </summary>
public sealed class HeaderMirror
{
    private static readonly MethodInfo Engine = typeof(Proofmark.Generator.ClaimGenerator).Assembly
        .GetType("Proofmark.Generator.DocClaims.ClaimsHeader", throwOnError: true)!
        .GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)!;

    public static TheoryData<string> Written =>
    [
        "Calc.Add", "MoreEnumerable.Batch(_, _)", "MoreEnumerable.Batch(_, int, _)", "MoreEnumerable.Batch[_, _](_, _)",
        "NodaTime.LocalDate(_, _, _)", "IPattern[_].Parse", "Instant.operator ==(_, _)", "Money.implicit operator decimal",
        "Money.explicit operator int?", "Instant.IComparable.CompareTo", "Calc.Add()", "Calc.operator true", "Calc.operator false(_)",
        "Calc.operator >>>(_, _)", "Calc.Add(int[], int[,], int?[], int ?)", "Calc . Add ( _ , _ )", "Calc.Add(System.Func[_, int])",
        "", "(x)", "_.Add", "Calc.", "Calc.operator", "Calc.operator foo", "Calc.implicit decimal", "Calc.explicit operator",
        "Calc.implicit operator (", "Calc.Add[_", "Calc.Add[)", "Calc.Add(_", "Calc.Add(_,)", "Calc.Add(_) x", "Calc.Add(Lib.)",
        "Calc.Add(List[int)", "Calc.Add(List[)", "Calc.Add(1x)", "operator ==", "Calc.Add(int[)", "Calc.Add(int[",
    ];

    public static TheoryData<string> RealPackages => [..
        Directory.EnumerateFiles(Path.Combine(Repository, "realpackages"), "*.claims", SearchOption.AllDirectories)
            .SelectMany(File.ReadLines)
            .Where(static line => line.Length > 0 && !char.IsWhiteSpace(line[0]) && line[0] != '#' && !line.StartsWith("using ", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    private static string Repository
    {
        get
        {
            var directory = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(directory, "Proofmark.slnx")))
            {
                directory = Path.GetDirectoryName(directory)!;
            }

            return directory;
        }
    }

    [Theory]
    [MemberData(nameof(Written))]
    [MemberData(nameof(RealPackages))]
    public void A_header_reads_as_the_generator_reads_it(string header)
    {
        var arguments = new object?[] { header, null };
        var engine = Engine.Invoke(null, arguments);

        var mirror = MemberHeader.Parse(header, out var error);

        Assert.Equal((engine is null, (string?)arguments[1]), (mirror is null, error));
    }

    // Headers made of the pieces a header is written with, well formed or not: names, dots, holes, brackets, operators.
    private static readonly Gen<string> Pieces = Gen.OneOf(
        [.. new[]
        {
            "Calc", "Lib", "Add", "_", "int", "x1", ".", ".", ",", ", ", " ", "(", ")", "[", "]", "?", "[,]",
            "operator ", "implicit ", "explicit ", "==", "+", ">>>", "true", "!", "1", "@", "(_, _)", "[_]",
        }.Select(Gen.Const)]).Array[1, 12].Select(static pieces => string.Concat(pieces));

    private static Gen<string> Pick(params string[] choices) => Gen.OneOf([.. choices.Select(Gen.Const)]);

    // A type as a header writes it: a hole, or a dotted name with type arguments, then ? and ranks.
    private static Gen<string> Type(int depth) => depth == 0
        ? Pick("_", "int", "Lib.Money", "string")
        : Gen.Select(
            Gen.OneOf(Type(0), Gen.Select(Pick("List", "Lib.Box", "Func"), Type(depth - 1).Array[1, 3], static (name, arguments) => $"{name}[{string.Join(", ", arguments)}]")),
            Pick("", "", "?", "[]", "[,]", "?[]"),
            static (type, suffix) => type + suffix);

    // A header as one is written: a dotted name, its type arguments and parameters, or an operator and its operands.
    private static readonly Gen<string> WellFormed = Gen.Select(
        Pick("Calc", "Lib.Calc", "Lib.Box[_]", "NodaTime.Text.InstantPattern"),
        Gen.OneOf(
            Gen.Select(Pick("Add", "Of", "Parse"), Gen.OneOf(Gen.Const(""), Type(1).Array[1, 2].Select(static types => $"[{string.Join(", ", types)}]")), static (name, arguments) => $".{name}{arguments}"),
            Pick(".operator ==", ".operator +", ".operator true", ".implicit operator decimal", ".explicit operator int?", "")),
        Gen.OneOf(Gen.Const(""), Gen.Const("()"), Type(2).Array[1, 3].Select(static types => $"({string.Join(", ", types)})")),
        Pick("", "", "", " ", "x", ")", "(", ",", "[", "."),
        static (type, member, parameters, noise) => type + member + parameters + noise);

    [Fact]
    public void Any_header_reads_as_the_generator_reads_it_its_shape_included() => Gen.OneOf(Pieces, WellFormed, WellFormed).Sample(static header =>
    {
        var arguments = new object?[] { header, null };
        var engine = Engine.Invoke(null, arguments);
        var mirror = MemberHeader.Parse(header, out var error);

        Assert.Equal((string?)arguments[1], error);
        Assert.Equal(Engined(engine), Mirrored(mirror));
    });

    [Fact]
    public void A_header_prints_back_and_each_of_its_shorter_spellings_reads_as_a_header_to_both() => WellFormed.Sample(static header =>
    {
        if (MemberHeader.Parse(header, out _) is not { } parsed)
        {
            return;
        }

        foreach (var text in (string[])[parsed.ToString(), .. Proofmark.Tool.Optimising.HeaderLadder.Of(parsed)])
        {
            var arguments = new object?[] { text, null };
            var engine = Engine.Invoke(null, arguments);
            Assert.Equal((text, (string?)null, true), (text, (string?)arguments[1], engine is not null));
            Assert.Equal(text, MemberHeader.Parse(text, out _)!.ToString());
        }

        Assert.Equal(Mirrored(parsed), Mirrored(MemberHeader.Parse(parsed.ToString(), out _)));
    });

    // The engine's header, read as text by its records' properties: the segments, the operator's token, the parameters.
    private static string? Engined(object? header) => header is null ? null : string.Join(" ",
        Text(Property(header, "Segments"), static segment => $"{Property(segment, "Name")}{Arguments(Property(segment, "Arguments"))}", "."),
        Property(header, "Operator") is { } op ? $"{Property(op, "Token")}{(Property(op, "Result") is { } result ? $" {EngineType(result)}" : "")}" : "-",
        Arguments(Property(header, "Parameters")));

    private static string Arguments(object? types) => types is null ? "-" : $"<{Text(types, EngineType)}>";

    private static string EngineType(object? type) => type!.GetType().Name switch
    {
        "HoleName" => "_",
        "Named" => $"{string.Join('.', (IEnumerable<string>)Property(type, "Parts")!)}{(Property(type, "Arguments") is System.Collections.ICollection { Count: > 0 } named ? $"<{Text(named, EngineType)}>" : "")}",
        "ArrayName" => $"{EngineType(Property(type, "Element"))}[{new string(',', (int)Property(type, "Commas")!)}]",
        _ => $"{EngineType(Property(type, "Inner"))}?",
    };

    private static string? Mirrored(MemberHeader? header) => header is null ? null : string.Join(" ",
        string.Join(".", header.Segments.Select(static segment => $"{segment.Name}{MirrorArguments(segment.Arguments)}")),
        header.Operator is { } op ? $"{op}{(header.Result is { } result ? $" {MirrorType(result)}" : "")}" : "-",
        MirrorArguments(header.Parameters));

    private static string MirrorArguments(IReadOnlyList<HeaderType>? types) => types is null ? "-" : $"<{string.Join(", ", types.Select(MirrorType))}>";

    private static string MirrorType(HeaderType type) =>
        $"{string.Join('.', type.Parts)}{(type.Arguments.Count > 0 ? $"<{string.Join(", ", type.Arguments.Select(MirrorType))}>" : "")}{type.Suffix}";

    private static string Text(object? items, Func<object?, string> each, string separator = ", ") =>
        string.Join(separator, ((System.Collections.IEnumerable)items!).Cast<object?>().Select(each));

    private static object? Property(object? of, string name) => of!.GetType().GetProperty(name)!.GetValue(of);

    [Fact]
    public void Every_operator_a_header_may_name_has_the_names_C_sharp_compiles_it_to()
    {
        string[] words = ["true", "false", "implicit", "explicit"];

        Assert.All(
            MemberHeader.Operators.Concat(words),
            static op => Assert.True(Proofmark.Tool.Measuring.Measures.OperatorNames.ContainsKey(op), op));
        Assert.Equal(MemberHeader.Operators.Length + words.Length, Proofmark.Tool.Measuring.Measures.OperatorNames.Count);
    }

    [Fact]
    public void A_header_s_parts_are_its_type_its_member_and_what_it_writes_to_narrow_them()
    {
        var batch = MemberHeader.Parse("MoreLinq.MoreEnumerable.Batch[_, _](IEnumerable[Func[_, int]], int, _)", out _)!;
        var conversion = MemberHeader.Parse("Money.implicit operator decimal", out _)!;
        var equality = MemberHeader.Parse("Instant.operator ==", out _)!;

        Assert.Equal(["MoreLinq", "MoreEnumerable", "Batch"], batch.Segments.Select(static segment => segment.Name));
        Assert.Equal((2, 3), (batch.Segments[^1].Arguments!.Count, batch.Parameters!.Count));
        Assert.Equal((4, 2), (batch.Parameters[0].Atoms, batch.Parameters[0].Depth));
        Assert.True(batch.Parameters[2].IsHole);
        Assert.False(batch.Parameters[1].IsHole);
        Assert.False(MemberHeader.Parse("Calc.Add(System.Int32)", out _)!.Parameters![0].IsHole);
        Assert.Equal(("implicit", null, "decimal"), (conversion.Operator, conversion.Parameters, conversion.Result?.ToString()));
        Assert.Equal("==", equality.Operator);
        Assert.Equal("?[,]", MemberHeader.Parse("Calc.Add(int?[,])", out _)!.Parameters![0].Suffix);
        Assert.True(MemberHeader.Names("Calc.Add"));
        Assert.True(MemberHeader.Names("C"));
        Assert.False(MemberHeader.Names("M:Lib.Calc.Add"));
    }
}
