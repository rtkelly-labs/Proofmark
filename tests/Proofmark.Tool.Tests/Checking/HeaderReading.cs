using CsCheck;
using Proofmark.Claims.Headers;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Measuring;
using Proofmark.Tool.Optimising;
using Xunit;

namespace Proofmark.Tool.Tests.Checking;

/// <summary>
/// The tool reads headers with Proofmark.Claims' own parser: what it measures of a header's types from their printed
/// text, the operator names it resolves a header to, and the shorter spellings optimise writes, which that parser reads
/// back as headers.
/// </summary>
public sealed class HeaderReading
{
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
        static (type, member, parameters) => type + member + parameters);

    [Fact]
    public void Each_shorter_spelling_of_a_header_reads_back_as_itself_and_is_less_specific() => WellFormed.Sample(static header =>
    {
        var parsed = ClaimsHeader.Parse(header, out var error);
        Assert.Equal((header, (string?)null), (header, error));
        var written = Specificity(parsed!);

        foreach (var rung in HeaderLadder.Of(parsed!))
        {
            var read = ClaimsHeader.Parse(rung, out error);
            Assert.Equal((rung, (string?)null, rung), (rung, error, read?.ToString()));
            Assert.True(Specificity(read!) < written, rung);
        }
    });

    private static int Specificity(ClaimsHeader header) =>
        (header.Segments[^1].Arguments ?? []).Concat(header.Parameters ?? []).Sum(HeaderTypes.Specificity);

    [Theory]
    [InlineData("int", 1, 0, false, 2)]
    [InlineData("_", 1, 0, true, 1)]
    [InlineData("NodaTime.LocalDate", 1, 0, false, 2)]
    [InlineData("IEnumerable[Func[_, int]]", 4, 2, false, 7)]
    [InlineData("int?[,]", 1, 0, false, 2)]
    [InlineData("List[_][]", 2, 1, false, 3)]
    [InlineData("Func[List[int], _]?", 4, 2, false, 7)]
    public void A_type_s_measures_are_read_from_how_it_is_written(string text, int atoms, int depth, bool hole, int specificity)
    {
        var type = ClaimTypeName.Parse(text, out _)!;

        Assert.Equal((atoms, depth, hole, specificity), (HeaderTypes.Atoms(type), HeaderTypes.Depth(type), HeaderTypes.IsHole(type), HeaderTypes.Specificity(type)));
    }

    [Fact]
    public void Every_operator_a_header_may_name_has_the_names_C_sharp_compiles_it_to()
    {
        string[] operators = [">>>", "==", "!=", "<=", ">=", "++", "--", "<<", ">>", "+", "-", "*", "/", "%", "<", ">", "!", "~", "&", "|", "^", "true", "false"];
        string[] conversions = ["implicit", "explicit"];

        Assert.All(operators, static op => Assert.Equal(op, ClaimsHeader.Parse($"Calc.operator {op}", out _)!.Operator!.Token));
        Assert.All(conversions, static word => Assert.Equal(word, ClaimsHeader.Parse($"Calc.{word} operator int", out _)!.Operator!.Token));
        Assert.Null(ClaimsHeader.Parse("Calc.operator =", out _));
        Assert.Equal(operators.Concat(conversions).Order(StringComparer.Ordinal), Measures.OperatorNames.Keys.Order(StringComparer.Ordinal));
    }
}
