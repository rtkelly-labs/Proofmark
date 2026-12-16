using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Proofmark.Regression.Tests.Traces;

/// <summary>
/// Every file in <c>Cases/</c> is one regression case: its trace through the pipeline is pinned by a snapshot in
/// <c>Snapshots/</c>, and the diagnostics it names in its <c>expect:</c> comments, written by hand, are exactly the
/// ones the trace finds. Adding a regression is adding one case file (run once, read the .received file, rename it).
/// <code>
/// # expect: PM0103 at add.claims.yaml:4:12     ──▶ the trace finds that diagnostic there, and no other
/// # expect: nothing                            ──▶ the trace finds no diagnostic
/// </code>
/// </summary>
public sealed partial class PipelineTraces
{
    private static readonly string CasesDirectory = Path.Combine(AppContext.BaseDirectory, "Cases");

    public static TheoryData<string> Cases => [.. CaseNames()];

    [Theory]
    [MemberData(nameof(Cases))]
    public Task Each_case_traces_to_its_snapshot(string name) =>
        Verify(Trace(name).Text).UseDirectory("Snapshots").UseFileName(name);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Each_case_finds_exactly_the_diagnostics_it_expects(string name)
    {
        var text = File.ReadAllText(Path.Combine(CasesDirectory, name));
        var expected = Expect().Matches(text).Select(static m => m.Groups[1].Value.Trim()).ToList();
        Assert.NotEmpty(expected);

        var found = Trace(name).Found;

        Assert.Equal(
            expected.Where(static e => e != "nothing").Order(StringComparer.Ordinal),
            found.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The hill-climb metric: which seams the cases cross and which codes they reach, derived from the traces rather
    /// than counted by hand.
    /// </summary>
    [Fact]
    public Task The_cases_cross_these_seams_and_reach_these_codes()
    {
        var traces = CaseNames().Select(Trace).ToList();
        var seams = traces.SelectMany(static t => t.Seams).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var codes = traces.SelectMany(static t => t.Found).Select(static f => f[..f.IndexOf(' ', StringComparison.Ordinal)])
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var summary = new StringBuilder()
            .Append(traces.Count).Append(" cases, ").Append(seams.Count).Append(" seams, ").Append(codes.Count).Append(" codes\n")
            .Append("seams:\n").AppendJoin("", seams.Select(static s => $"  {s}\n"))
            .Append("codes: ").AppendJoin(" ", codes).Append('\n')
            .ToString();

        return Verify(summary).UseDirectory("Snapshots").UseFileName("summary");
    }

    private static IEnumerable<string> CaseNames() =>
        Directory.GetFiles(CasesDirectory).Select(static f => Path.GetFileName(f)).Order(StringComparer.Ordinal);

    private static PipelineTrace Trace(string name) =>
        Pipeline.Run(name, File.ReadAllText(Path.Combine(CasesDirectory, name)).ReplaceLineEndings("\n"));

    [GeneratedRegex(@"^\s*(?:#|//)\s*expect:\s*(.+)$", RegexOptions.Multiline)]
    private static partial Regex Expect();
}
