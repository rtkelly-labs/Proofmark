using Proofmark.Hosting.Tests.YamlHost;
using Xunit;

namespace Proofmark.Hosting.Tests;

/// <summary>
/// The toy YAML host, run through the catalogue end to end: it finds claims and Gherkin under their operations, and
/// every diagnostic, its own or one on a fragment, lands at its own file and line.
/// </summary>
public sealed class TestHostEndToEnd
{
    private static readonly HostCatalog Catalog = new([new YamlClaimsHost()]);

    private static readonly HostDocument Calculator = new(
        "calculator.claims.yaml",
        """
        # claims about a calculator
        add:
          - 1, 2 ── add(a, b) ──▶ 3   # a plain claim
          - "\"a\", \"b\" ── add(a, b) ──▶ \"ab\""
          - |
            Scenario: adds two numbers

              When add(1, 2)
              Then 3

        concat:
          - "[] ── concat(xs) ──▶ \"\""
        """);

    private static HostReading Read(HostDocument document) => Catalog.Read(document, TestContext.Current.CancellationToken);

    [Fact]
    public void It_finds_each_claim_and_scenario_under_its_operation()
    {
        var reading = Read(Calculator);

        Assert.Empty(reading.Diagnostics);
        Assert.Equal(
            [
                (FragmentKind.Claims, "add", "1, 2 ── add(a, b) ──▶ 3"),
                (FragmentKind.Claims, "add", "\"a\", \"b\" ── add(a, b) ──▶ \"ab\""),
                (FragmentKind.Gherkin, "add", "Scenario: adds two numbers\n\n  When add(1, 2)\n  Then 3"),
                (FragmentKind.Claims, "concat", "[] ── concat(xs) ──▶ \"\""),
            ],
            reading.Fragments.Select(f => (f.Kind, f.Subject, f.Text)));
    }

    [Theory]
    [InlineData(0, 1, 1, "calculator.claims.yaml:3:5")]  // a plain claim starts after '- '
    [InlineData(1, 1, 1, "calculator.claims.yaml:4:6")]  // an escaped quote maps to its backslash
    [InlineData(1, 1, 2, "calculator.claims.yaml:4:8")]  // and what follows it, past the escape
    [InlineData(2, 3, 3, "calculator.claims.yaml:8:7")]  // a block's line, its indentation taken off
    [InlineData(3, 1, 25, "calculator.claims.yaml:12:31")] // a caret after the end of a claim
    public void A_position_in_a_fragment_maps_to_its_own_file_and_line(int fragment, int line, int column, string expected) =>
        Assert.Equal(expected, Read(Calculator).Fragments[fragment].Locate(line, column).ToString());

    [Fact]
    public void A_diagnostic_on_a_fragment_renders_at_the_hosts_own_line()
    {
        // As a parser would report "add" in the scenario's When step: fragment line 3, column 8.
        var block = Read(Calculator).Fragments[2];
        var diagnostic = new HostDiagnostic("YH00", "'add' is here", block.Locate(3, 8));

        Assert.Equal(
            """
            error YH00 at calculator.claims.yaml:8:12
                  When add(1, 2)
                       ^ 'add' is here
            """,
            diagnostic.Render(Calculator));
    }

    [Fact]
    public void Reading_the_same_text_twice_gives_equal_fragments() =>
        Assert.Equal(Read(Calculator).Fragments, Read(new HostDocument(Calculator.Path, Calculator.Text)).Fragments);

    [Fact]
    public void What_it_cant_read_is_reported_at_its_own_file_line_and_column()
    {
        var document = new HostDocument(
            "bad.claims.yaml",
            """
              - 1 ──▶ 1
            add:
              - "1 \n 2"
              - "open
              -
              - |
              - [] ──▶ 0
            oops
            """);

        var reading = Read(document);

        Assert.Empty(reading.Fragments);
        Assert.Equal(
            """
            error YH01 at bad.claims.yaml:1:3
              - 1 ──▶ 1
              ^ a claim needs the operation it is about above it, e.g. 'add:'
            error YH03 at bad.claims.yaml:3:8
              - "1 \n 2"
                   ^ this host knows the escapes \" and \\ only; write the character itself
            error YH02 at bad.claims.yaml:4:5
              - "open
                ^ this quoted claim is never closed; end it with '"'
            error YH05 at bad.claims.yaml:5:3
              -
              ^ this item is empty; write a claim after '- '
            error YH05 at bad.claims.yaml:6:5
              - |
                ^ this block is empty; write a scenario under '|', indented further
            error YH06 at bad.claims.yaml:7:5
              - [] ──▶ 0
                ^ YAML reads a plain item starting with '[' as something else; quote the claim
            error YH04 at bad.claims.yaml:8:1
            oops
            ^ this host reads 'operation:' lines and '- claim' items under them; this line is neither
            """,
            string.Join('\n', reading.Diagnostics.Select(d => d.Render(document))));
    }

    [Fact]
    public void It_reads_only_its_own_documents() =>
        Assert.Equal(
            """
            error PM0901 at calculator.feature:1:1
            Feature: calculator
            ^ no host reads 'calculator.feature'; the hosts are yaml-claims
            """,
            Assert.Single(Read(new HostDocument("calculator.feature", "Feature: calculator")).Diagnostics).Render(new HostDocument("calculator.feature", "Feature: calculator")));
}
