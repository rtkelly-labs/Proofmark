using System.Reflection;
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
        Assert.Equal(("implicit", null), (conversion.Operator, conversion.Parameters));
        Assert.Equal("==", equality.Operator);
        Assert.Equal("?[,]", MemberHeader.Parse("Calc.Add(int?[,])", out _)!.Parameters![0].Suffix);
        Assert.True(MemberHeader.Names("Calc.Add"));
        Assert.True(MemberHeader.Names("C"));
        Assert.False(MemberHeader.Names("M:Lib.Calc.Add"));
    }
}
