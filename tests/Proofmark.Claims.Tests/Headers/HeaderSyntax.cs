using Proofmark.Claims.Headers;
using Xunit;

namespace Proofmark.Claims.Tests.Headers;

/// <summary>
/// A <c>.claims</c> header names its member, with holes; it reads as a <see cref="ClaimsHeader"/> and prints back as
/// it was written, and a header that is no member's name says why.
/// </summary>
public sealed class HeaderSyntax
{
    [Theory]
    [InlineData("Calc.Add")]
    [InlineData("Lib.Calc.Add(_, _)")]
    [InlineData("Calc.Add()")]
    [InlineData("MoreEnumerable.Batch(_, int, _)")]
    [InlineData("MoreEnumerable.Batch[_, _](_, _)")]
    [InlineData("LocalDate(_, _, _)")]
    [InlineData("IPattern[_].Parse(string)")]
    [InlineData("Instant.operator ==(_, _)")]
    [InlineData("Every.operator >>>")]
    [InlineData("Every.operator true(Every)")]
    [InlineData("Every.operator false")]
    [InlineData("Money.implicit operator decimal")]
    [InlineData("Money.explicit operator Lib.Money?(int[,])")]
    [InlineData("Instant.IComparable[Instant].CompareTo(Instant?)")]
    [InlineData("Seq.Of(Func[_, Dictionary[string, int[]]], List[int][])")]
    public void A_header_prints_back_as_it_was_written(string text)
    {
        var header = ClaimsHeader.Parse(text, out var error);

        Assert.Null(error);
        Assert.True(ClaimsHeader.Names(text));
        Assert.Equal(text, header!.ToString());
    }

    [Fact]
    public void A_header_reads_into_its_segments_operator_and_parameters()
    {
        var header = ClaimsHeader.Parse("IPattern[_].Format( int ,  long? )", out _)!;

        Assert.Equal(["IPattern", "Format"], header.Segments.Select(segment => segment.Name));
        Assert.Equal(ClaimTypeName.Hole, Assert.Single(header.Segments[0].Arguments!));
        Assert.Null(header.Segments[1].Arguments);
        Assert.Null(header.Operator);
        Assert.Equal(["int", "long?"], header.Parameters!.Select(type => type.ToString()));
        var conversion = ClaimsHeader.Parse("Money.implicit operator decimal", out _)!.Operator!;
        Assert.Equal(("implicit", "decimal"), (conversion.Token, conversion.Result!.ToString()));
    }

    [Fact]
    public void A_header_built_from_its_parts_prints_as_a_claims_file_writes_it()
    {
        var pattern = new HeaderSegment("IPattern", [ClaimTypeName.Hole]);
        var header = new ClaimsHeader([pattern, new HeaderSegment("Parse", null)], null, [ClaimTypeName.Parse("string", out _)!]);
        var conversion = new ClaimsHeader([new HeaderSegment("Money", null)], new HeaderOperator("explicit", ClaimTypeName.Parse("decimal", out _)), null);

        Assert.Equal("IPattern[_]", pattern.ToString());
        Assert.Equal("IPattern[_].Parse(string)", header.ToString());
        Assert.Equal("Money.explicit operator decimal", conversion.ToString());
    }

    [Theory]
    [InlineData("M:Lib.Calc.Add(System.Int32,System.Int32)")]
    [InlineData("P:Lib.Box.Value")]
    public void A_documentation_ID_is_no_name(string text) => Assert.False(ClaimsHeader.Names(text));

    [Fact]
    public void A_one_letter_header_is_a_name() => Assert.True(ClaimsHeader.Names("x"));

    [Theory]
    [InlineData("Lib.Calc.Add(", "a type is missing at the end")]
    [InlineData("Lib.Calc.Add(int", "')' is missing at column 17")]
    [InlineData("Lib.Calc.Add(int) x", "'x' follows the member; a header ends with its parameters, such as Calc.Add(_, _)")]
    [InlineData("Lib..Add", "'.' at column 5 begins no name; write the type, then the member, such as Calc.Add")]
    [InlineData("_.Add", "'_' at column 1 begins no name; write the type, then the member, such as Calc.Add")]
    [InlineData("Lib.", "a name is missing at the end")]
    [InlineData("Lib.Box.operator ?", "'operator' is followed by no operator C# lets a type define, such as operator ==")]
    [InlineData("Lib.Box.operator maybe", "'operator' is followed by no operator C# lets a type define, such as operator ==")]
    [InlineData("Lib.Box.implicit int", "'implicit' is followed by no operator; write implicit operator and the type it converts to, such as implicit operator decimal")]
    [InlineData("Lib.Box.explicit int", "'explicit' is followed by no operator; write explicit operator and the type it converts to, such as implicit operator decimal")]
    [InlineData("Lib.Box.implicit operator", "a type is missing at the end")]
    [InlineData("Lib.Calc.Count[_", "']' is missing at column 17")]
    [InlineData("Lib.Calc.Add(Func[int)", "']' is missing at column 22 to close the type arguments")]
    [InlineData("Lib.Calc.Add(System.)", "a name is missing after '.' at column 20")]
    [InlineData("Lib.Calc.Add(int,)", "')' at column 18 begins no type; write a type name or _")]
    public void A_header_that_is_no_name_says_why(string text, string message)
    {
        Assert.Null(ClaimsHeader.Parse(text, out var error));
        Assert.Equal(message, error);
    }

    [Theory]
    [InlineData("", "a type is missing at the end")]
    [InlineData("[int]", "'[' at column 1 begins no type; write a type name or _")]
    [InlineData("Func[, int]", "',' at column 6 begins no type; write a type name or _")]
    [InlineData("System.", "a name is missing after '.' at column 7")]
    [InlineData("System.Local.", "a name is missing after '.' at column 13")]
    [InlineData("Func[int,]", "']' at column 10 begins no type; write a type name or _")]
    [InlineData("List[int", "']' is missing at column 9 to close the type arguments")]
    [InlineData("int)", "')' follows the type")]
    public void A_type_name_that_is_no_type_says_why(string text, string message)
    {
        Assert.Null(ClaimTypeName.Parse(text, out var error));
        Assert.Equal(message, error);
    }

    [Theory]
    [InlineData("_")]
    [InlineData("int")]
    [InlineData("NodaTime.LocalDate")]
    [InlineData("Func[_, Func[string, bool]]")]
    [InlineData("int[]")]
    [InlineData("int[,,]")]
    [InlineData("int?[]")]
    [InlineData("int[]?")]
    public void A_type_name_prints_back_as_it_was_written(string text)
    {
        Assert.Equal(text, ClaimTypeName.Parse(text, out _)!.ToString());
    }

    [Fact]
    public void A_null_text_is_refused_as_an_argument()
    {
        _ = Assert.Throws<ArgumentNullException>(() => ClaimsHeader.Parse(null!, out _));
        _ = Assert.Throws<ArgumentNullException>(() => ClaimsHeader.Names(null!));
        _ = Assert.Throws<ArgumentNullException>(() => ClaimTypeName.Parse(null!, out _));
    }
}
