using Xunit;

namespace Proofmark.Hosting.Tests;

/// <summary>
/// The host contract, as the catalogue enforces it: each document has exactly one host, never a hidden pick; a
/// host's fault is reported as the host's, never thrown into the build; a host maps text only into the document it
/// read; and every diagnostic renders at the document's own line, with a caret under the column.
/// </summary>
public sealed class HostContract
{
    private static readonly HostDocument Notes = new("notes.txt", "just notes\n");
    private static readonly HostDocument Add = new("add.claims.yaml", "add:\n  - 1, 2 ── add(a, b) ──▶ 3\n");

    private sealed class StubHost(string name, Func<string, bool> reads, Func<HostDocument, HostReading?>? read = null) : IHost
    {
        public string Name => name;

        public bool Reads(string path) => reads(path);

        public HostReading Read(HostDocument document, CancellationToken cancellationToken) => read is null ? HostReading.Empty : read(document)!;
    }

    private static StubHost Reading(string name, Func<HostDocument, HostReading?>? read = null) => new(name, static _ => true, read);

    private static StubHost NotReading(string name) => new(name, static _ => false);

    private static string Rendered(HostCatalog catalog, HostDocument document) =>
        Assert.Single(catalog.Read(document, TestContext.Current.CancellationToken).Diagnostics).Render(document);

    [Fact]
    public void The_one_host_that_reads_a_document_reads_it()
    {
        var fragment = new FragmentWriter(Add.Path, new DocumentPosition(2, 5)).Write("1, 2 ── add(a, b) ──▶ 3", new DocumentPosition(2, 5)).ToFragment(FragmentKind.Claims, "add");
        var reading = new HostReading([fragment], []);
        var catalog = new HostCatalog([NotReading("gherkin"), Reading("yaml-claims", _ => reading)]);

        Assert.Same(reading, catalog.Read(Add, TestContext.Current.CancellationToken));
        Assert.Equal(["gherkin", "yaml-claims"], catalog.Hosts.Select(h => h.Name));
    }

    [Fact]
    public void A_document_no_host_reads_names_the_hosts() =>
        Assert.Equal(
            """
            error PM0901 at notes.txt:1:1
            just notes
            ^ no host reads 'notes.txt'; the hosts are gherkin and yaml-claims
            """,
            Rendered(new HostCatalog([NotReading("gherkin"), NotReading("yaml-claims")]), Notes));

    [Fact]
    public void An_empty_catalogue_says_so() =>
        Assert.Equal(
            """
            error PM0901 at notes.txt:1:1
            just notes
            ^ no host reads 'notes.txt'; the catalogue has no hosts
            """,
            Rendered(new HostCatalog([]), Notes));

    [Fact]
    public void A_message_lists_at_most_ten_hosts() =>
        Assert.Equal(
            """
            error PM0901 at notes.txt:1:1
            just notes
            ^ no host reads 'notes.txt'; the hosts are h1, h2, h3, h4, h5, h6, h7, h8, h9, h10 and 2 more
            """,
            Rendered(new HostCatalog(Enumerable.Range(1, 12).Select(i => NotReading($"h{i}"))), Notes));

    [Fact]
    public void A_message_quotes_at_most_sixty_characters_of_a_path()
    {
        var document = new HostDocument(new string('a', 70) + ".txt", "x");

        Assert.Equal(
            $"""
            error PM0901 at {document.Path}:1:1
            x
            ^ no host reads '{new string('a', 59)}…'; the hosts are gherkin
            """,
            Rendered(new HostCatalog([NotReading("gherkin")]), document));
    }

    [Fact]
    public void Ten_hosts_and_a_sixty_character_path_are_shown_whole()
    {
        var document = new HostDocument(new string('a', 56) + ".txt", "x");

        Assert.Equal(
            $"""
            error PM0901 at {document.Path}:1:1
            x
            ^ no host reads '{document.Path}'; the hosts are h1, h2, h3, h4, h5, h6, h7, h8, h9 and h10
            """,
            Rendered(new HostCatalog(Enumerable.Range(1, 10).Select(i => NotReading($"h{i}"))), document));
    }

    [Fact]
    public void Two_hosts_for_one_document_is_an_error_not_a_pick() =>
        Assert.Equal(
            """
            error PM0902 at add.claims.yaml:1:1
            add:
            ^ yaml-claims, other-yaml and gherkin each read 'add.claims.yaml'; a document has one host, so narrow what all but one of them read
            """,
            Rendered(new HostCatalog([Reading("yaml-claims"), Reading("other-yaml"), NotReading("x"), Reading("gherkin")]), Add));

    public static TheoryData<string, IHost> FaultyHosts => new()
    {
        { "throws while reading", Reading("yaml-claims", static _ => throw new InvalidOperationException("boom")) },
        { "returns no reading", Reading("yaml-claims", static _ => null) },
        { "builds a reading without fragments", Reading("yaml-claims", static _ => new HostReading(null!, [])) },
        { "builds a reading without diagnostics", Reading("yaml-claims", static _ => new HostReading([], null!)) },
        { "returns a null fragment", Reading("yaml-claims", static _ => new HostReading([null!], [])) },
        { "returns a fragment without a map", Reading("yaml-claims", static _ => new HostReading([new HostedFragment(FragmentKind.Claims, null, string.Empty, null!)], [])) },
        { "throws choosing documents", new StubHost("yaml-claims", static _ => throw new FormatException("boom")) },
    };

    [Theory]
    [MemberData(nameof(FaultyHosts))]
    public void A_faulty_host_is_reported_as_the_hosts_fault_never_thrown(string fault, IHost host)
    {
        Assert.NotEmpty(fault);
        Assert.Equal(
            """
            error PM0903 at add.claims.yaml:1:1
            add:
            ^ the yaml-claims host failed on 'add.claims.yaml'; the fault is in the host, not in the document
            """,
            Rendered(new HostCatalog([host]), Add));
    }

    [Fact]
    public void A_host_maps_text_only_into_the_document_it_read()
    {
        var stray = new FragmentWriter("other.yaml", new DocumentPosition(1, 1)).Write("1 ──▶ 1", new DocumentPosition(1, 1)).ToFragment(FragmentKind.Claims);
        var host = Reading("yaml-claims", _ => new HostReading([stray], []));

        Assert.Equal(
            """
            error PM0904 at add.claims.yaml:1:1
            add:
            ^ the yaml-claims host mapped text to 'other.yaml' while reading 'add.claims.yaml'; a host maps text into the document it read
            """,
            Rendered(new HostCatalog([host]), Add));
    }

    [Fact]
    public void Cancelling_stops_reading_and_is_not_a_fault()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var throwsInRead = Reading("a", static _ => throw new OperationCanceledException());
        var throwsInReads = new StubHost("b", static _ => throw new OperationCanceledException());

        _ = Assert.Throws<OperationCanceledException>(() => new HostCatalog([Reading("a")]).Read(Add, cancelled.Token));
        _ = Assert.Throws<OperationCanceledException>(() => new HostCatalog([throwsInRead]).Read(Add, TestContext.Current.CancellationToken));
        _ = Assert.Throws<OperationCanceledException>(() => new HostCatalog([throwsInReads]).Read(Add, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_null_argument_is_refused_by_name()
    {
        var diagnostic = new HostDiagnostic("YH00", "here", new SourceLocation("t.yaml", 1, 1));

        Assert.Equal("document", Assert.Throws<ArgumentNullException>(() => new HostCatalog([Reading("a")]).Read(null!, TestContext.Current.CancellationToken)).ParamName);
        Assert.Equal("document", Assert.Throws<ArgumentNullException>(() => diagnostic.Render(null!)).ParamName);
    }

    [Theory]
    [InlineData("\tadd: 1", 3, "\t ^ here")]  // the caret copies the line's tabs
    [InlineData("ab", 5, "    ^ here")]       // and can sit past the line's end
    public void A_caret_sits_under_its_column(string line, int column, string caret) =>
        Assert.Equal(
            $"error YH00 at t.yaml:1:{column}\n{line}\n{caret}",
            new HostDiagnostic("YH00", "here", new SourceLocation("t.yaml", 1, column)).Render(new HostDocument("t.yaml", line)));

    [Theory]
    [InlineData("other.yaml", 1)] // a diagnostic on another document
    [InlineData("t.yaml", 4)]     // a line the document doesn't have
    public void Without_its_line_a_diagnostic_renders_its_message_after_the_header(string path, int line) =>
        Assert.Equal(
            $"error YH00 at {path}:{line}:1\nhere",
            new HostDiagnostic("YH00", "here", new SourceLocation(path, line, 1)).Render(new HostDocument("t.yaml", "a\nb")));

    [Theory]
    [InlineData("a\nb", 1, "a")]
    [InlineData("a\r\nb", 1, "a")] // without its line break
    [InlineData("a\nb", 2, "b")]
    [InlineData("a\nb\n", 3, "")]
    [InlineData("a\nb", 3, null)]
    [InlineData("a\nb", 0, null)]
    [InlineData("\nb", 1, "")]    // an empty first line
    [InlineData("\nb", 2, "b")]
    public void A_document_gives_its_lines(string text, int line, string? expected) =>
        Assert.Equal(expected, new HostDocument("t.yaml", text).Line(line));

    [Fact]
    public void An_empty_reading_has_nothing() =>
        Assert.Equal((0, 0), (HostReading.Empty.Fragments.Count, HostReading.Empty.Diagnostics.Count));
}
