using Proofmark.Claims.Headers;
using Proofmark.Tool.Claims;
using Proofmark.Tool.Optimising;
using Xunit;

namespace Proofmark.Tool.Tests.Optimising;

/// <summary>
/// R3: a header that names its member is written with less (no parameter list, no type arguments, or holes for some of
/// their types), least specific first, where a build shows every claim of its block binding the same.
/// </summary>
public sealed class Respell
{
    // Lines: Add's header 3 (claims 4, 5), Parse's 7 (8), a conversion 10, a header that does not parse 13, a doc ID 16,
    // and a header with no claims 19: only Add and Parse have spellings to try.
    private const string Headed = """
        using Lib.Text

        Lib.Calc.Add(int, int)
            Add(1, 2) --> 3
            Add(2, 2) --> 4

        Lib.Calc.Parse(string)
            Parse("x") --> throws BadInput

        Lib.Money.implicit operator decimal
            1 --> 1

        Lib.Calc.Bad(
            1 --> 1

        M:Lib.Calc.Twice(System.Int32)
            Twice(1) --> 2

        Lib.Calc.Empty(int)

        """;

    // ── The spellings ───────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Calc.Add(int, int)", "Calc.Add|Calc.Add(_, _)|Calc.Add(_, int)|Calc.Add(int, _)")]
    [InlineData("Calc.Add(a, b, c, d, e)", "Calc.Add|Calc.Add(_, _, _, _, _)")]
    [InlineData("Calc.Of[int](List[int]?)", "Calc.Of|Calc.Of(_)|Calc.Of[_]|Calc.Of[int]|Calc.Of[_](_)|Calc.Of[int](_)|Calc.Of(List[int]?)|Calc.Of[_](List[int]?)")]
    [InlineData("Instant.operator -(Instant, Duration)", "Instant.operator -|Instant.operator -(_, _)|Instant.operator -(_, Duration)|Instant.operator -(Instant, _)")]
    [InlineData("Calc.Add(_, _)", "Calc.Add")]
    [InlineData("Calc.Add", "")]
    [InlineData("Calc.Add()", "")]
    [InlineData("Money.implicit operator decimal", "")]
    [InlineData("Money.explicit operator int?(Money)", "Money.explicit operator int?|Money.explicit operator int?(_)")]
    public void A_header_s_spellings_write_less_least_specific_first(string header, string rungs) =>
        Assert.Equal(rungs.Length == 0 ? [] : rungs.Split('|'), HeaderLadder.Of(ClaimsHeader.Parse(header, out _)!));

    [Fact]
    public void A_header_with_many_types_is_tried_with_a_bounded_number_of_spellings()
    {
        var rungs = HeaderLadder.Of(ClaimsHeader.Parse("Calc.Mix[a, b, c, d](e, f, g, h)", out _)!);

        Assert.Equal(HeaderLadder.Rungs, rungs.Count);
        Assert.Equal("Calc.Mix", rungs[0]);
    }

    [Theory]
    [InlineData("Lib.Box[_].Get[_, _](IEnumerable[Func[_, int]], int?[,], _)")]
    [InlineData("Instant.operator ==(_, _)")]
    [InlineData("Calc.operator true")]
    [InlineData("Money.implicit operator List[int]?(_)")]
    [InlineData("NodaTime.LocalDate")]
    [InlineData("Calc.Add()")]
    public void A_header_prints_as_a_claims_file_writes_it(string header) =>
        Assert.Equal(header, ClaimsHeader.Parse(header, out _)!.ToString());

    // ── Proving them ────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task Each_header_takes_the_least_specific_spelling_under_which_its_claims_bind_the_same(string newline)
    {
        using var tool = Project(out var claims, newline);
        tool.Facts.Answer = request => Bound(request, claims, static (header, line) => header switch
        {
            "Lib.Calc.Add" => null,
            "Lib.Calc.Add(_, _)" => "Add(long, long)",
            _ => $"{(header.StartsWith("Lib.Calc.Add", StringComparison.Ordinal) ? "Add(int, int)" : header)} {line}",
        }, header => header == "Lib.Calc.Add" ? [new ToolDiagnostic(claims, 4, 5, ToolDiagnostic.Error, "PM0521", "could call any of", Bound: true)] : []);
        tool.Facts.Answer = Normalised(tool.Facts.Answer, "Lib.Calc.Parse(string)", "Lib.Calc.Parse");

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests", "--write"));

        Assert.Equal(
            $"""
            {tool.Context.Show(claims)}:3: R3 writes 'Lib.Calc.Add(_, int)' for 'Lib.Calc.Add(int, int)'
            {tool.Context.Show(claims)}:7: R3 writes 'Lib.Calc.Parse' for 'Lib.Calc.Parse(string)'
            2 lines bind the same when rewritten, written; 0 not rewritten

            """,
            tool.Out);
        Assert.Equal(4, tool.Facts.Requests.Count);
        Assert.Equal(
            Headed.Replace("Lib.Calc.Add(int, int)", "Lib.Calc.Add(_, int)", StringComparison.Ordinal).Replace("Lib.Calc.Parse(string)", "Lib.Calc.Parse", StringComparison.Ordinal).Replace("\n", newline, StringComparison.Ordinal),
            await File.ReadAllTextAsync(claims, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_header_whose_every_spelling_binds_differently_or_fails_keeps_what_it_writes()
    {
        using var tool = Project(out var claims);
        tool.Facts.Answer = request => Bound(
            request, claims, static (header, line) => header.StartsWith("Lib.Calc.Add", StringComparison.Ordinal) ? $"{header} {line}" : $"Parse {line}",
            header => header.StartsWith("Lib.Calc.Parse", StringComparison.Ordinal) && header != "Lib.Calc.Parse(string)" ? [new ToolDiagnostic(claims, 7, 1, ToolDiagnostic.Error, "PM0529", "no member", Bound: true)] : []);

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests"));

        Assert.Equal("0 lines bind the same when rewritten; 0 not rewritten\n", tool.Out);
        Assert.Equal(1 + 4, tool.Facts.Requests.Count);
    }

    [Fact]
    public async Task A_block_no_test_binds_is_not_tried()
    {
        using var tool = Project(out var claims);
        tool.Facts.Answer = request => Bound(request, claims, static (header, line) => header.StartsWith("Lib.Calc.Add", StringComparison.Ordinal) ? null : $"Parse {line}");

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests"));

        Assert.Equal($"{tool.Context.Show(claims)}:7: R3 writes 'Lib.Calc.Parse' for 'Lib.Calc.Parse(string)'\n1 line binds the same when rewritten (--write applies them); 0 not rewritten\n", tool.Out);
        Assert.DoesNotContain(tool.Facts.Requests, static request => request.Texts.Values.Any(static text => text.Contains("Lib.Calc.Add\n", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Spellings_that_move_a_line_outside_their_blocks_or_do_not_build_are_all_refused(bool moved)
    {
        using var tool = Project(out var claims);
        tool.Facts.Answer = request =>
        {
            var bound = Bound(request, claims, static (header, line) => $"{(header.StartsWith("Lib.Calc.Add", StringComparison.Ordinal) ? "Add" : header.StartsWith("Lib.Calc.Parse", StringComparison.Ordinal) ? "Parse" : header)} {line}");
            var changed = request.Texts.Count > 0 && !request.Texts[claims].Contains("Lib.Calc.Parse(string)", StringComparison.Ordinal);
            return !changed ? bound
                : moved ? bound with { Facts = bound.Facts.ToDictionary(static pair => pair.Key, pair => pair.Key.Line == 17 ? ["Twice(long)"] : pair.Value) }
                : bound with { Succeeded = false };
        };

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests"));

        // Parse's two spellings each move a line or fail the build, refusing Add's alongside; Add's third is kept.
        Assert.Equal($"{tool.Context.Show(claims)}:3: R3 writes 'Lib.Calc.Add(_, int)' for 'Lib.Calc.Add(int, int)'\n1 line binds the same when rewritten (--write applies them); 0 not rewritten\n", tool.Out);
        Assert.Equal(1 + 3, tool.Facts.Requests.Count);
    }

    [Fact]
    public async Task Without_a_build_a_spelling_is_listed_where_the_docs_narrow_it_to_one_overload()
    {
        using var tool = Project(out var claims);
        var docs = tool.Write("Lib.xml", """
            <doc><members>
            <member name="M:Lib.Calc.Add(System.Int32,System.Int32)" />
            <member name="M:Lib.Calc.Add(System.Int32)" />
            <member name="M:Lib.Calc.Parse(System.String)" />
            </members></doc>
            """);

        Assert.Equal(0, await tool.Run("optimise", "Lib.Tests", "--no-build", "--docs", docs));

        Assert.Equal(
            $"""
            {tool.Context.Show(claims)}:3: R3 writes 'Lib.Calc.Add(_, _)' for 'Lib.Calc.Add(int, int)': not proven (--no-build)
            {tool.Context.Show(claims)}:7: R3 writes 'Lib.Calc.Parse' for 'Lib.Calc.Parse(string)': not proven (--no-build)
            0 lines bind the same when rewritten; 2 not rewritten

            """,
            tool.Out);
    }

    [Fact]
    public async Task A_header_under_no_project_is_listed_unproven()
    {
        using var tool = new ToolHarness();
        var loose = tool.Write("loose.claims", Headed);

        Assert.Equal(0, await tool.Run("optimise", "loose.claims"));

        Assert.Equal(
            """
            loose.claims:3: R3 writes 'Lib.Calc.Add' for 'Lib.Calc.Add(int, int)': not proven: no project builds this file
            loose.claims:7: R3 writes 'Lib.Calc.Parse' for 'Lib.Calc.Parse(string)': not proven: no project builds this file
            0 lines bind the same when rewritten; 2 not rewritten

            """,
            tool.Out);
        Assert.Empty(tool.Facts.Requests);
        Assert.Equal(Headed, await File.ReadAllTextAsync(loose, TestContext.Current.CancellationToken));
    }

    private static ToolHarness Project(out string claims, string newline = "\n")
    {
        var tool = new ToolHarness();
        _ = tool.Write("Lib.Tests/Lib.Tests.csproj", "<Project />");
        claims = tool.Write("Lib.Tests/claims/lib.claims", Headed.Replace("\n", newline, StringComparison.Ordinal));
        return tool;
    }

    /// <summary>The facts of a build of the file as <paramref name="request"/> gives it: each claim line binds what
    /// <paramref name="bind"/> says under its header as written, or nothing; with the diagnostics each header gives.</summary>
    private static FactsResult Bound(FactsRequest request, string claims, Func<string, int, string?> bind, Func<string, IReadOnlyList<ToolDiagnostic>>? diagnose = null)
    {
        var lines = (request.Texts.GetValueOrDefault(claims) ?? File.ReadAllText(claims)).Replace("\r", "", StringComparison.Ordinal).Split('\n');
        var facts = new Dictionary<(string, int), IReadOnlyList<string>>();
        var diagnostics = new List<ToolDiagnostic>();
        var header = "";
        for (var at = 0; at < lines.Length; at++)
        {
            if (lines[at].StartsWith("    ", StringComparison.Ordinal))
            {
                if (bind(header, at + 1) is { } fact)
                {
                    facts[(claims, at + 1)] = [fact];
                }
            }
            else if (lines[at].Length > 0)
            {
                header = lines[at];
                diagnostics = [.. diagnostics, .. diagnose?.Invoke(header) ?? []];
            }
        }

        return new FactsResult(true, diagnostics, facts);
    }

    /// <summary>An answer that binds a header's spelling as it binds <paramref name="spelling"/>, the same member.</summary>
    private static Func<FactsRequest, FactsResult> Normalised(Func<FactsRequest, FactsResult> answer, string written, string spelling) => request =>
        answer(request with { Texts = request.Texts.ToDictionary(static pair => pair.Key, pair => pair.Value.Replace($"{spelling}\n", $"{written}\n", StringComparison.Ordinal).Replace($"{spelling}\r\n", $"{written}\r\n", StringComparison.Ordinal)) });
}
